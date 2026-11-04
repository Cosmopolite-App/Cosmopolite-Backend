
using Cosmopolite.Api.Data;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class UnconfirmedAccountCleanupTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private readonly AuthSecurityEnvironment _environment;

    public UnconfirmedAccountCleanupTests(
        AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    [Fact]
    public async Task Cleanup_ShouldDeleteOnlyExpiredUnconfirmedAccounts()
    {
        using var factory = _environment.NewFactory();
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var cleanup = scope.ServiceProvider
            .GetRequiredService<UnconfirmedAccountCleanupService>();

        var now = DateTime.UtcNow;

        async Task<ApplicationUser> CreateUserAsync(
            DateTime createdAt,
            bool confirmed)
        {
            var email = $"cleanup-{Guid.NewGuid():N}@example.com";

            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                EmailConfirmed = confirmed,
                CreatedAtUtc = createdAt
            };

            var result = await userManager.CreateAsync(
                user,
                "TestPassword123!");

            Assert.True(result.Succeeded);

            return user;
        }

        // Konto 8-dniowe, niepotwierdzone — do usunięcia.
        var expired = await CreateUserAsync(
            now.AddDays(-8), false);

        // Konto 6-dniowe, niepotwierdzone — zostaje.
        var fresh = await CreateUserAsync(
            now.AddDays(-6), false);

        // Konto 8-dniowe, potwierdzone — zostaje.
        var confirmed = await CreateUserAsync(
            now.AddDays(-8), true);

        // Dodajemy dane powiązane ze starym kontem.
        db.UserProfiles.Add(new UserProfile
        {
            UserId = expired.Id,
            DisplayName = "Expired User"
        });

        db.EmailVerificationSessions.Add(
            new EmailVerificationSession
            {
                UserId = expired.Id,
                TokenHash =
                    $"{Guid.NewGuid():N}{Guid.NewGuid():N}",
                ExpiresAtUtc = now.AddHours(1)
            });

        db.RegistrationRecoveryTokens.Add(
            new RegistrationRecoveryToken
            {
                UserId = expired.Id,
                TokenHash =
                    $"{Guid.NewGuid():N}{Guid.NewGuid():N}",
                ExpiresAtUtc = now.AddHours(1)
            });

        await db.SaveChangesAsync();

        // ACT
        var deleted = await cleanup.CleanupAsync();

        // ASSERT — usunięto dokładnie jedno konto.
        Assert.Equal(1, deleted);

        Assert.False(await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == expired.Id));

        Assert.True(await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == fresh.Id));

        Assert.True(await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == confirmed.Id));

        // Dane starego konta też muszą zniknąć.
        Assert.False(await db.UserProfiles.AsNoTracking()
            .AnyAsync(p => p.UserId == expired.Id));

        Assert.False(await db.EmailVerificationSessions
            .AsNoTracking()
            .AnyAsync(s => s.UserId == expired.Id));

        Assert.False(await db.RegistrationRecoveryTokens
            .AsNoTracking()
            .AnyAsync(t => t.UserId == expired.Id));

        // Ponowne uruchomienie niczego nie usuwa.
        Assert.Equal(0, await cleanup.CleanupAsync());
    }
}
