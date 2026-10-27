
using System.Security.Cryptography;
using System.Text;
using Cosmopolite.Api.Services.Auth;
using Xunit;

namespace Cosmopolite.Api.Tests.Services.Auth;

public sealed class EmailVerificationTokenServiceTests
{
    private readonly EmailVerificationTokenService _service = new();

    [Fact]
    public void CreateSession_ShouldGenerate64CharacterToken()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Act
        var result = _service.CreateSession(userId, now);

        // Assert
        Assert.Equal(64, result.Token.Length);
        Assert.Matches("^[A-F0-9]{64}$", result.Token);
        Assert.Equal(userId, result.Session.UserId);
    }

    [Fact]
    public void CreateSession_ShouldStoreSHA256HashInsteadOfToken()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Act
        var result = _service.CreateSession(userId, now);

        var expectedHash = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(result.Token)));

        // Assert
        Assert.Equal(expectedHash, result.Session.TokenHash);
        Assert.NotEqual(result.Token, result.Session.TokenHash);
        Assert.Equal(64, result.Session.TokenHash.Length);
    }

    [Fact]
    public void CreateSession_ShouldExpireAfter24Hours()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = new DateTime(
            2026, 10, 27, 12, 0, 0,
            DateTimeKind.Utc);

        // Act
        var result = _service.CreateSession(userId, now);

        // Assert
        Assert.Equal(now, result.Session.CreatedAtUtc);
        Assert.Equal(
            now.AddHours(24),
            result.Session.ExpiresAtUtc);

        Assert.Null(result.Session.RevokedAtUtc);
    }

    [Fact]
    public void CreateSession_ShouldGenerateDifferentTokens()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Act
        var first = _service.CreateSession(userId, now);
        var second = _service.CreateSession(userId, now);

        // Assert
        Assert.NotEqual(first.Token, second.Token);
        Assert.NotEqual(
            first.Session.TokenHash,
            second.Session.TokenHash);

        Assert.NotEqual(first.Session.Id, second.Session.Id);
    }

    [Fact]
    public void ComputeHash_ShouldBeDeterministic()
    {
        // Arrange
        const string token = "TEST_TOKEN_VALUE";

        // Act
        var first = _service.ComputeHash(token);
        var second = _service.ComputeHash(token);

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
    }
}
