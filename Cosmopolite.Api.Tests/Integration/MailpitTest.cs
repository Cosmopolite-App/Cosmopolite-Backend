
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MariaDb;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class MailpitTests
{
    [Fact]
    public async Task RegisterAndConfirm_ShouldWorkWithRealSmtp()
    {
        // 1. Tymczasowa baza.
        await using var mariaDb = new MariaDbBuilder("mariadb:11.4")
            .WithDatabase("cosmopolite_tests")
            .WithUsername("cosmo_test")
            .WithPassword("TestPassword123!")
            .Build();

        // 2. Tymczasowy serwer pocztowy.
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

        // 3. Uruchom API z konfiguracją testową.
        using var factory = new CosmopoliteTestFactory(
            mariaDb.GetConnectionString(),
            mailpit.Hostname,
            mailpit.GetMappedPublicPort(1025));

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        // 4. Sprawdź bazę docelową przed migracjami.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            Assert.Equal(
                "cosmopolite_tests",
                db.Database.GetDbConnection().Database);

            await db.Database.MigrateAsync();
        }

        // 5. Rejestracja.
        var email = $"test-{Guid.NewGuid():N}@example.com";

        var registration = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = "TestPassword123!",
                displayName = "Test Explorer"
            });

        Assert.Equal(HttpStatusCode.Accepted, registration.StatusCode);

        // Uzyskujemy sesję weryfikacyjną,
        // potwierdzając znajomość hasła.
        using var resume = await client.PostAsJsonAsync(
            "/api/auth/resume-verification",
            new
            {
                email,
                password = "TestPassword123!"
            });

        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);

        var session = await resume.Content
            .ReadFromJsonAsync<ResumeVerificationResponse>();

        Assert.NotNull(session);

        // 6. Odczytaj e-mail przechwycony przez Mailpit.
        using var mailClient = new HttpClient
        {
            BaseAddress = new Uri(
                $"http://{mailpit.Hostname}:{mailpit.GetMappedPublicPort(8025)}")
        };

        var message = await mailClient.GetStringAsync(
            "/view/latest.txt");

        var match = Regex.Match(
            message,
            @"Your verification code:\s*(\d{6})");

        Assert.True(match.Success, "PIN not found in test email.");

        var pin = match.Groups[1].Value;

        // 7. Potwierdź konto przez rzeczywisty endpoint.
        var confirmation = await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new
            {
                verificationToken = session.VerificationToken,
                code = pin
            });

        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
    }
}
