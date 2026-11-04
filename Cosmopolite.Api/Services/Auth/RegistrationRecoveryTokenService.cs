using System.Security.Cryptography;
using System.Text;
using Cosmopolite.Api.Models.Accounts;

namespace Cosmopolite.Api.Services.Auth;

public sealed class RegistrationRecoveryTokenService
{
    private const int TokenSizeInBytes = 32;
    
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(1);

    public (RegistrationRecoveryToken Record, string Token) CreateToken(Guid userId, DateTime nowUtc)
    {
        var tokenBytes = RandomNumberGenerator.GetBytes(TokenSizeInBytes);

        var token = Convert.ToHexString(tokenBytes);

        var record = new RegistrationRecoveryToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = ComputeHash(token),
            CreatedAtUtc = nowUtc,
            ExpiresAtUtc = nowUtc.Add(TokenLifetime)
        };
        
        return (record, token);
    }

    public string ComputeHash(string token)
    {
        var tokenBytes = Encoding.UTF8.GetBytes(token);
        
        var hashBytes = SHA256.HashData(tokenBytes);

        return Convert.ToHexString(hashBytes);
    }
}