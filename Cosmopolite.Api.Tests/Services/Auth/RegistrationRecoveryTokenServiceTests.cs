using System.Security.Cryptography;
using System.Text;
using Cosmopolite.Api.Services.Auth;
using Xunit;

namespace Cosmopolite.Api.Tests.Services.Auth;

public sealed class RegistrationRecoveryTokenServiceTests
{
    private readonly RegistrationRecoveryTokenService _service = new();

    [Fact]
    public void CreateToken_ShouldGenerate64CharacterToken()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Act
        var result = _service.CreateToken(userId, now);

        // Assert
        Assert.Matches("^[A-F0-9]{64}$", result.Token);
        Assert.Equal(userId, result.Record.UserId);
    }

    [Fact]
    public void CreateToken_ShouldStoreHashInsteadOfRawToken()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Act
        var result = _service.CreateToken(userId, now);

        var expectedHash = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(result.Token)));

        // Assert
        Assert.Equal(expectedHash, result.Record.TokenHash);
        Assert.NotEqual(result.Token, result.Record.TokenHash);
    }

    [Fact]
    public void CreateToken_ShouldExpireAfterOneHour()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = new DateTime(
            2026, 10, 27, 12, 0, 0,
            DateTimeKind.Utc);

        // Act
        var result = _service.CreateToken(userId, now);

        // Assert
        Assert.Equal(now, result.Record.CreatedAtUtc);
        Assert.Equal(now.AddHours(1), result.Record.ExpiresAtUtc);
        Assert.Null(result.Record.ConsumedAtUtc);
        Assert.Null(result.Record.RevokedAtUtc);
    }

    [Fact]
    public void CreateToken_ShouldGenerateUniqueTokens()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Act
        var first = _service.CreateToken(userId, now);
        var second = _service.CreateToken(userId, now);

        // Assert
        Assert.NotEqual(first.Token, second.Token);
        Assert.NotEqual(
            first.Record.TokenHash,
            second.Record.TokenHash);
    }
}