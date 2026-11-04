
using System.Data;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Services.Auth;

public sealed record RegistrationRecoveryEmail(
    string Email,
    string Token
);

public sealed class RegistrationRecoveryService
{
    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RegistrationRecoveryTokenService _tokenService;

    public RegistrationRecoveryService(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RegistrationRecoveryTokenService tokenService)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _tokenService = tokenService;
    }

    public async Task<RegistrationRecoveryEmail?> PrepareAsync(
        string email,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = _userManager.NormalizeEmail(email.Trim());

        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return null;
        }
        
        var userId = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.NormalizedEmail == normalizedEmail)
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (userId is null)
        {
            return null;
        }
        
        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var users = await _dbContext.Users
            .FromSqlInterpolated(
                $"SELECT * FROM `AspNetUsers` WHERE `Id` = {userId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var user = users.SingleOrDefault();

        if (user is null ||
            user.DeletedAtUtc is not null ||
            user.EmailConfirmed ||
            user.NormalizedEmail != normalizedEmail ||
            string.IsNullOrWhiteSpace(user.Email))
        {
            return null;
        }

        var now = DateTime.UtcNow;
        
        var dailyCount = await _dbContext.RegistrationRecoveryTokens
            .CountAsync(t =>
                t.UserId == user.Id &&
                t.CreatedAtUtc >= now.AddHours(-24),
                cancellationToken);

        if (dailyCount >= 3)
        {
            return null;
        }

        var recentlyIssued = await _dbContext.RegistrationRecoveryTokens
            .AnyAsync(t =>
                t.UserId == user.Id &&
                t.CreatedAtUtc > now.AddMinutes(-15),
                cancellationToken);

        if (recentlyIssued)
        {
            return null;
        }
        
        var created = _tokenService.CreateToken(user.Id, now);

        _dbContext.RegistrationRecoveryTokens.Add(created.Record);

        await _dbContext.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new RegistrationRecoveryEmail(
            user.Email,
            created.Token
        );
    }
    
    public async Task<IdentityResult?> CompleteAsync(
        string token,
        string displayName,
        string newPassword,
        CancellationToken cancellationToken)
    {
        if (token.Length != 64 ||
            token.Any(c => !Uri.IsHexDigit(c)) ||
            string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var tokenHash = _tokenService.ComputeHash(token);
        
        var candidate = await _dbContext.RegistrationRecoveryTokens
            .AsNoTracking()
            .Where(t => t.TokenHash == tokenHash)
            .Select(t => new { t.Id, t.UserId })
            .SingleOrDefaultAsync(cancellationToken);

        if (candidate is null)
        {
            return null;
        }
        
        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);
        
        var users = await _dbContext.Users
            .FromSqlInterpolated(
                $"SELECT * FROM `AspNetUsers` WHERE `Id` = {candidate.UserId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var oldUser = users.SingleOrDefault();

        if (oldUser is null ||
            oldUser.EmailConfirmed ||
            oldUser.DeletedAtUtc is not null ||
            string.IsNullOrWhiteSpace(oldUser.Email))
        {
            return null;
        }
        
        var recovery = await _dbContext.RegistrationRecoveryTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(
                t => t.Id == candidate.Id,
                cancellationToken);

        var now = DateTime.UtcNow;

        if (recovery is null ||
            recovery.UserId != oldUser.Id ||
            recovery.TokenHash != tokenHash ||
            recovery.ExpiresAtUtc <= now ||
            recovery.ConsumedAtUtc is not null ||
            recovery.RevokedAtUtc is not null)
        {
            return null;
        }
        
        var email = oldUser.Email!;

        var deleted = await _userManager.DeleteAsync(oldUser);

        if (!deleted.Succeeded)
        {
            throw new InvalidOperationException("Could not remove unverified registration.");
        }
        
        var newUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            CreatedAtUtc = now
        };

        var created = await _userManager.CreateAsync(
            newUser,
            newPassword);

        if (!created.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return created;
        }
        
        _dbContext.UserProfiles.Add(new UserProfile
        {
            UserId = newUser.Id,
            DisplayName = displayName.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);
        
        await transaction.CommitAsync(cancellationToken);

        return IdentityResult.Success;
    }

}
