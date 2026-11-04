
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Cosmopolite.Api.Models.Accounts;
using DotNet.Testcontainers.Builders;
using Testcontainers.MariaDb;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class VerificationSessionSecurityTests
{
    [Fact]
    public async Task ConfirmEmail_ShouldRejectInvalidExpiredAndRevokedSessions()
    {
        // 1. Uruchom testową MariaDB.
        await using var mariaDb = new MariaDbBuilder("mariadb:11.4")
            .WithDatabase("cosmopolite_tests")
            .WithUsername("cosmo_test")
            .WithPassword("TestPassword123!")
            .Build();

        // 2. Uruchom testowy SMTP.
        await using var mailpit = new ContainerBuilder("axllent/mailpit:v1.27.4")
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

        // 3. Uruchom testową instancję API.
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

        // 4. Zarejestruj konto.
        var email = $"security-{Guid.NewGuid():N}@example.com";

        var registration = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = "TestPassword123!",
                displayName = "Security Tester"
            });

        
        Assert.Equal(
            HttpStatusCode.Accepted,
            registration.StatusCode);

// Pobieramy użytkownika z testowej MariaDB.
        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);

// Pobieramy nowy token sesji weryfikacyjnej.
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

// Zachowujemy te same nazwy pól,
// z których korzysta dalsza część testu.
        var data = (
            UserId: user.Id,
            VerificationToken: resumed.VerificationToken
        );

// 5. Wygeneruj prawidłowy PIN przez Identity.


        var correctPin = await userManager
            .GenerateEmailConfirmationTokenAsync(user);

        // Funkcja pomocnicza do sprawdzania odrzucenia.
        async Task AssertRejected(string token)
        {
            var response = await client.PostAsJsonAsync(
                "/api/auth/confirm-email",
                new
                {
                    verificationToken = token,
                    code = correctPin
                });

            Assert.Equal(
                HttpStatusCode.BadRequest,
                response.StatusCode);
        }

        // TEST A: Niepoprawny format.
        await AssertRejected("INVALID_TOKEN");

        // TEST B: Losowy token, którego nie ma w bazie.
        var unknownToken = Convert.ToHexString(
            RandomNumberGenerator.GetBytes(32));

        await AssertRejected(unknownToken);

        // TEST C: Wygasła sesja.
        var expired = DateTime.UtcNow.AddMinutes(-1);

        var updated = await db.EmailVerificationSessions
            .Where(s => s.UserId == data.UserId && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    s => s.ExpiresAtUtc,
                    expired));

        Assert.Equal(1, updated);

        await AssertRejected(data.VerificationToken);

        // TEST D: Unieważniona sesja.
        var now = DateTime.UtcNow;
        var future = now.AddHours(1);

        updated = await db.EmailVerificationSessions
            .Where(s => s.UserId == data.UserId && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(s => s.ExpiresAtUtc, future)
                    .SetProperty(
                        s => s.RevokedAtUtc,
                        (DateTime?)now));

        Assert.Equal(1, updated);

        await AssertRejected(data.VerificationToken);

        // 6. Sprawdź, czy konto nie zostało potwierdzone.
        var savedUser = await db.Users
            .AsNoTracking()
            .SingleAsync(u => u.Id == data.UserId);

        Assert.False(savedUser.EmailConfirmed);

        // Nieważne sesje nie mogą zużywać prób PIN-u.
        Assert.Equal(
            0,
            savedUser.EmailConfirmationFailedAttempts);
    }
}
