
using System.Net;
using System.Net.Http.Json;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using Cosmopolite.Api.Models.Accounts;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MariaDb;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class CrossAccountVerificationTests
{
    [Fact]
    public async Task ConfirmEmail_ShouldNotAcceptAnotherUsersPin()
    {
        // ARRANGE: Tymczasowa MariaDB.
        await using var mariaDb = new MariaDbBuilder("mariadb:11.4")
            .WithDatabase("cosmopolite_tests")
            .WithUsername("cosmo_test")
            .WithPassword("TestPassword123!")
            .Build();

        // Tymczasowy Mailpit.
        await using var mailpit =
            new ContainerBuilder("axllent/mailpit:v1.27.4")
                .WithPortBinding(1025, true)
                .WithPortBinding(8025, true)
                .WithWaitStrategy(
                    Wait.ForUnixContainer()
                        .UntilHttpRequestIsSucceeded(
                            request => request
                                .ForPort(8025)
                                .ForPath("/api/v1/messages")))
                .Build();

        await mariaDb.StartAsync();
        await mailpit.StartAsync();

        // Uruchom prawdziwe API.
        using var factory = new CosmopoliteTestFactory(
            mariaDb.GetConnectionString(),
            mailpit.Hostname,
            mailpit.GetMappedPublicPort(1025));

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        await db.Database.MigrateAsync();

        // Funkcja pomocnicza do rejestracji.
        
        async Task<(Guid UserId, string VerificationToken)> RegisterAsync(
            string email)
        {
            // Rejestracja nowego użytkownika.
            using var response = await client.PostAsJsonAsync(
                "/api/auth/register",
                new
                {
                    email,
                    password = "TestPassword123!",
                    displayName = "Test Explorer"
                });

            Assert.Equal(
                HttpStatusCode.Accepted,
                response.StatusCode);

            // Identyfikator odczytujemy z testowej bazy.
            var user = await userManager.FindByEmailAsync(email);

            Assert.NotNull(user);

            // Wznawiamy weryfikację, żeby uzyskać token sesji.
            using var resumeResponse = await client.PostAsJsonAsync(
                "/api/auth/resume-verification",
                new
                {
                    email,
                    password = "TestPassword123!"
                });

            Assert.Equal(
                HttpStatusCode.OK,
                resumeResponse.StatusCode);

            var resumed = await resumeResponse.Content
                .ReadFromJsonAsync<ResumeVerificationResponse>();

            Assert.NotNull(resumed);

            return (user.Id, resumed.VerificationToken);
        }

        // 1. Zarejestruj dwóch różnych użytkowników.
        var emailA = $"user-a-{Guid.NewGuid():N}@example.com";
        var emailB = $"user-b-{Guid.NewGuid():N}@example.com";

        var accountA = await RegisterAsync(emailA);
        var accountB = await RegisterAsync(emailB);

        Assert.NotEqual(accountA.UserId, accountB.UserId);
        Assert.NotEqual(
            accountA.VerificationToken,
            accountB.VerificationToken);

        // 2. Pobierz konta z Identity.
        var userA = await userManager.FindByIdAsync(
            accountA.UserId.ToString());

        var userB = await userManager.FindByIdAsync(
            accountB.UserId.ToString());

        Assert.NotNull(userA);
        Assert.NotNull(userB);

        // 3. Wygeneruj prawidłowe PIN-y.
        var pinA = await userManager
            .GenerateEmailConfirmationTokenAsync(userA);

        var pinB = await userManager
            .GenerateEmailConfirmationTokenAsync(userB);

        // Wyeliminuj przypadkową zgodność dwóch PIN-ów.
        for (var i = 0; i < 10 && pinA == pinB; i++)
        {
            var update = await userManager
                .UpdateSecurityStampAsync(userB);

            Assert.True(update.Succeeded);

            pinB = await userManager
                .GenerateEmailConfirmationTokenAsync(userB);
        }

        Assert.NotEqual(pinA, pinB);

        // ACT: Token A + PIN B.
        var invalidConfirmation = await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new
            {
                verificationToken = accountA.VerificationToken,
                code = pinB
            });

        // ASSERT: Próba musi zostać odrzucona.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            invalidConfirmation.StatusCode);

        // 4. Sprawdź stan obu kont.
        var savedA = await db.Users
            .AsNoTracking()
            .SingleAsync(u => u.Id == accountA.UserId);

        var savedB = await db.Users
            .AsNoTracking()
            .SingleAsync(u => u.Id == accountB.UserId);

        Assert.False(savedA.EmailConfirmed);
        Assert.False(savedB.EmailConfirmed);

        // Błędna próba dotyczy tylko użytkownika A.
        Assert.Equal(
            1,
            savedA.EmailConfirmationFailedAttempts);

        Assert.Equal(
            0,
            savedB.EmailConfirmationFailedAttempts);

        // 5. Teraz poprawnie potwierdź konto B.
        var validB = await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new
            {
                verificationToken = accountB.VerificationToken,
                code = pinB
            });

        Assert.Equal(HttpStatusCode.OK, validB.StatusCode);

        // Potwierdzenie B nie może automatycznie potwierdzić A.
        savedA = await db.Users
            .AsNoTracking()
            .SingleAsync(u => u.Id == accountA.UserId);

        Assert.False(savedA.EmailConfirmed);

        // 6. Poprawnie potwierdź konto A.
        var validA = await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new
            {
                verificationToken = accountA.VerificationToken,
                code = pinA
            });

        Assert.Equal(HttpStatusCode.OK, validA.StatusCode);

        // 7. Zweryfikuj ostateczny stan.
        savedA = await db.Users
            .AsNoTracking()
            .SingleAsync(u => u.Id == accountA.UserId);

        savedB = await db.Users
            .AsNoTracking()
            .SingleAsync(u => u.Id == accountB.UserId);

        Assert.True(savedA.EmailConfirmed);
        Assert.True(savedB.EmailConfirmed);

        // Wszystkie sesje muszą być unieważnione.
        var sessions = await db.EmailVerificationSessions
            .AsNoTracking()
            .Where(s =>
                s.UserId == accountA.UserId ||
                s.UserId == accountB.UserId)
            .ToListAsync();

        Assert.Equal(4, sessions.Count);

        Assert.All(
            sessions,
            s => Assert.NotNull(s.RevokedAtUtc));
    }
}
