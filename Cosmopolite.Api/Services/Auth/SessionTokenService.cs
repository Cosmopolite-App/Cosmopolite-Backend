
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Security.Claims;

using Cosmopolite.Api.Data;
using Cosmopolite.Api.Models.Accounts;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cosmopolite.Api.Services.Auth;

public sealed record SessionTokens(
    string TokenType,
    string AccessToken,
    long ExpiresIn,
    string RefreshToken);

public sealed record SessionDeviceInfo(
    string? DeviceName,
    string? Platform,
    string? OperatingSystem,
    string? AppVersion);

public sealed record ActiveSessionResponse(
    Guid SessionId,
    string DeviceName,
    string Platform,
    string? OperatingSystem,
    string? AppVersion,
    DateTime CreatedAtUtc,
    DateTime LastLoginAtUtc,
    DateTime LastActivityAtUtc,
    DateTime ExpiresAtUtc,
    bool isCurrentSession);

public sealed class SessionTokenService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IOptionsMonitor<BearerTokenOptions> tokenOptions)
{
    public async Task<SessionTokens> CreateAsync(
        ApplicationUser user,
        SessionDeviceInfo device,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid();

        var (raw, refreshToken) = CreateRefreshToken(
            user,
            sessionId,
            now);

        var platform = device.Platform?.Trim().ToLowerInvariant() switch
        {
            "ios" => "iOS",
            "android" => "Android",
            "web" => "Web",
            _ => "Unknown"
        };

        var session = new UserSession
        {
            Id = sessionId,
            UserId = user.Id,

            DeviceName = string.IsNullOrWhiteSpace(device.DeviceName) ? "Unknown device" : device.DeviceName.Trim(),

            Platform = platform,

            OperatingSystem = device.OperatingSystem?.Trim(),

            AppVersion = device.AppVersion?.Trim(),

            CreatedAtUtc = now,
            LastLoginAtUtc = now,
            LastActivityAtUtc = now,

            ExpiresAtUtc = refreshToken.ExpiresAtUtc
        };
        
        db.UserSessions.Add(session);
        db.RefreshTokens.Add(refreshToken);
        
        await db.SaveChangesAsync(ct);

        return await BuildResponseAsync(
            user,
            raw,
            sessionId);
    }

    
    
public async Task<SessionTokens?> RotateAsync(
    string? rawToken,
    CancellationToken ct = default)
{
    if (string.IsNullOrWhiteSpace(rawToken) ||
        rawToken.Length != 97 ||
        rawToken[32] != '.' ||
        !Guid.TryParseExact(
            rawToken[..32], "N", out var userId))
    {
        return null;
    }

    var user = await users.FindByIdAsync(
        userId.ToString());

    if (user is null ||
        user.DeletedAtUtc is not null ||
        !user.EmailConfirmed ||
        string.IsNullOrEmpty(user.SecurityStamp))
    {
        return null;
    }

    var hash = HashToken(
        rawToken,
        user.SecurityStamp);

    var initialToken = await db.RefreshTokens
        .AsNoTracking()
        .SingleOrDefaultAsync(
            x => x.TokenHash == hash &&
                 x.UserId == user.Id,
            ct);

    if (initialToken is null)
        return null;

    await using var transaction =
        await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, ct);

    var now = DateTime.UtcNow;

    // Acquire a write lock on the session.
    var sessionUpdated = await db.UserSessions
        .Where(x =>
            x.Id == initialToken.TokenFamilyId &&
            x.UserId == user.Id &&
            x.RevokedAtUtc == null &&
            x.ExpiresAtUtc > now)
        .ExecuteUpdateAsync(setters => setters
            .SetProperty(
                x => x.LastActivityAtUtc,
                now), ct);

    if (sessionUpdated != 1)
    {
        await transaction.RollbackAsync(ct);
        return null;
    }

    now = DateTime.UtcNow;

    // Read the token again after acquiring the lock.
    var current = await db.RefreshTokens
        .AsNoTracking()
        .SingleOrDefaultAsync(
            x => x.Id == initialToken.Id &&
                 x.UserId == user.Id,
            ct);

    if (current is null)
    {
        await transaction.RollbackAsync(ct);
        return null;
    }

    // Detect reuse of an already rotated token.
    if (current.RevokedAtUtc is not null)
    {
        if (current.ReplacedByTokenId is not null)
        {
            await RevokeFamilyAsync(
                current.TokenFamilyId,
                now,
                ct);

            await transaction.CommitAsync(ct);
        }
        else
        {
            await transaction.RollbackAsync(ct);
        }

        return null;
    }

    if (current.ExpiresAtUtc <= now)
    {
        await transaction.RollbackAsync(ct);
        return null;
    }

    var sessionIsActive = await db.UserSessions
        .AsNoTracking()
        .AnyAsync(x =>
            x.Id == current.TokenFamilyId &&
            x.UserId == user.Id &&
            x.RevokedAtUtc == null &&
            x.ExpiresAtUtc > now,
            ct);

    if (!sessionIsActive)
    {
        await transaction.RollbackAsync(ct);
        return null;
    }

    var (newRaw, replacement) =
        CreateRefreshToken(
            user,
            current.TokenFamilyId,
            now);

    var affected = await db.RefreshTokens
        .Where(x =>
            x.Id == current.Id &&
            x.UserId == user.Id &&
            x.RevokedAtUtc == null &&
            x.ExpiresAtUtc > now)
        .ExecuteUpdateAsync(setters => setters
            .SetProperty(
                x => x.RevokedAtUtc,
                (DateTime?)now)
            .SetProperty(
                x => x.ReplacedByTokenId,
                (Guid?)replacement.Id),
            ct);

    if (affected != 1)
    {
        await RevokeFamilyAsync(
            current.TokenFamilyId,
            now,
            ct);

        await transaction.CommitAsync(ct);

        return null;
    }

    db.RefreshTokens.Add(replacement);

    await db.UserSessions
        .Where(x =>
            x.Id == current.TokenFamilyId &&
            x.UserId == user.Id)
        .ExecuteUpdateAsync(setters => setters
            .SetProperty(
                x => x.LastActivityAtUtc,
                now)
            .SetProperty(
                x => x.ExpiresAtUtc,
                replacement.ExpiresAtUtc),
            ct);

    await db.SaveChangesAsync(ct);

    // Build the response before committing rotation.
    var response = await BuildResponseAsync(
        user,
        newRaw,
        current.TokenFamilyId);

    await transaction.CommitAsync(ct);

    return response;
}

    
    public async Task RevokeSessionAsync(
        string? rawToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken) ||
            rawToken.Length != 97 ||
            rawToken[32] != '.' ||
            !Guid.TryParseExact(
                rawToken[..32], "N", out var userId))
        {
            return;
        }

        var user = await users.FindByIdAsync(
            userId.ToString());

        if (user is null ||
            string.IsNullOrEmpty(user.SecurityStamp))
        {
            return;
        }

        var hash = HashToken(
            rawToken,
            user.SecurityStamp);

        var token = await db.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.TokenHash == hash &&
                     x.UserId == user.Id,
                ct);

        if (token is null)
            return;

        var now = DateTime.UtcNow;

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, ct);

        await db.UserSessions
            .Where(x =>
                x.Id == token.TokenFamilyId &&
                x.UserId == user.Id &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.RevokedAtUtc,
                    (DateTime?)now), ct);

        await db.RefreshTokens
            .Where(x =>
                x.UserId == user.Id &&
                x.TokenFamilyId == token.TokenFamilyId &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.RevokedAtUtc,
                    (DateTime?)now), ct);

        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<ActiveSessionResponse>>
        ListActiveSessionsAsync(
            Guid userId,
            Guid currentSessionId,
            CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        return await db.UserSessions
            .AsNoTracking()
            .Where(session =>
                session.UserId == userId &&
                session.RevokedAtUtc == null &&
                session.ExpiresAtUtc > now)
            .OrderByDescending(session => session.LastActivityAtUtc)
            .Select(session => new ActiveSessionResponse(
                session.Id,
                session.DeviceName,
                session.Platform,
                session.OperatingSystem,
                session.AppVersion,
                session.CreatedAtUtc,
                session.LastLoginAtUtc,
                session.LastActivityAtUtc,
                session.ExpiresAtUtc,
                session.Id == currentSessionId))
            .ToListAsync(ct);
    }
    
    public async Task RevokeBySessionIdAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, ct);

        var affected = await db.UserSessions
            .Where(session =>
                session.Id == sessionId &&
                session.UserId == userId &&
                session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    session => session.RevokedAtUtc,
                    (DateTime?)now), ct);

        if (affected == 1)
        {
            await db.RefreshTokens
                .Where(token =>
                    token.UserId == userId &&
                    token.TokenFamilyId == sessionId &&
                    token.RevokedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        token => token.RevokedAtUtc,
                        (DateTime?)now), ct);
        }

        await transaction.CommitAsync(ct);
    }
    
    private async Task RevokeFamilyAsync(
        Guid familyId,
        DateTime now,
        CancellationToken ct)
    {
        await db.UserSessions
            .Where(x =>
                x.Id == familyId &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.RevokedAtUtc,
                    (DateTime?)now), ct);

        await db.RefreshTokens
            .Where(x =>
                x.TokenFamilyId == familyId &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.RevokedAtUtc,
                    (DateTime?)now), ct);
    }

    private (string Raw, RefreshToken Entity)
        CreateRefreshToken(
            ApplicationUser user,
            Guid familyId,
            DateTime now)
    {
        if (string.IsNullOrEmpty(user.SecurityStamp))
        {
            throw new InvalidOperationException(
                "User SecurityStamp is missing.");
        }

        var random = RandomNumberGenerator.GetBytes(32);

        var raw = $"{user.Id:N}." +
                  Convert.ToHexString(random);

        var refreshLifetime = tokenOptions
            .Get(IdentityConstants.BearerScheme)
            .RefreshTokenExpiration;

        var entity = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(
                raw, user.SecurityStamp),
            TokenFamilyId = familyId,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(refreshLifetime)
        };

        return (raw, entity);
    }

    private static string HashToken(
        string raw,
        string securityStamp)
    {
        var hash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(securityStamp),
            Encoding.UTF8.GetBytes(raw));

        return Convert.ToHexString(hash);
    }

    
    private async Task<SessionTokens> BuildResponseAsync(
        ApplicationUser user,
        string refreshToken,
        Guid sessionId)
    {
        var options = tokenOptions.Get(
            IdentityConstants.BearerScheme);

        var now = DateTimeOffset.UtcNow;

        var principal =
            await signIn.CreateUserPrincipalAsync(user);

        if (principal.Identity is not ClaimsIdentity identity)
        {
            throw new InvalidOperationException(
                "Claims identity is unavailable.");
        }

        identity.AddClaim(new Claim(
            "cosmopolite:session_id",
            sessionId.ToString("D")));

        var ticket = new AuthenticationTicket(
            principal,
            new AuthenticationProperties
            {
                ExpiresUtc = now.Add(
                    options.BearerTokenExpiration)
            },
            $"{IdentityConstants.BearerScheme}:AccessToken");

        var accessToken =
            options.BearerTokenProtector.Protect(ticket);

        return new SessionTokens(
            "Bearer",
            accessToken,
            (long)options.BearerTokenExpiration.TotalSeconds,
            refreshToken);
    }
}
