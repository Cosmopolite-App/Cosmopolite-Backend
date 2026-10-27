using System.Security.Cryptography;
using System.Text;
using Cosmopolite.Api.Models.Accounts;

namespace Cosmopolite.Api.Services.Auth;

public sealed class EmailVerificationTokenService
{
    private const int TokenSizeBytes = 32;
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(24);

    public (EmailVerificationSession Session, string Token) CreateSession(Guid userId, DateTime nowUtc)
    {
        var tokenBytes = RandomNumberGenerator.GetBytes(TokenSizeBytes);

        var token = Convert.ToHexString(tokenBytes);

        var session = new EmailVerificationSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = ComputeHash(token),
            CreatedAtUtc = nowUtc,
            ExpiresAtUtc = nowUtc.Add(SessionLifetime),
            RevokedAtUtc = null
        };
        
        return (session, token);
    }

    public string ComputeHash(string token)
    {
        var tokenBytes = Encoding.UTF8.GetBytes(token);

        var hashBytes = SHA256.HashData(tokenBytes);
        
        return Convert.ToHexString(hashBytes);
    }
}