
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cosmopolite.Api.Data;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MariaDb;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class MailpitLocalizationTests
{
    [Fact]
    public async Task RegistrationEmails_ShouldUseCorrectLanguage()
    {
        // 1. Uruchamiamy testową bazę MariaDB.
        await using var mariaDb = new MariaDbBuilder("mariadb:11.4")
            .WithDatabase("cosmopolite_tests")
            .WithUsername("cosmo_test")
            .WithPassword("TestPassword123!")
            .Build();

        // 2. Uruchamiamy testowy Mailpit.
        await using var mailpit = new ContainerBuilder("axllent/mailpit:v1.27.4")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(
                Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request =>
                        request.ForPort(8025)
                            .ForPath("/api/v1/messages")))
            .Build();

        await mariaDb.StartAsync();
        await mailpit.StartAsync();

        // 3. Uruchamiamy prawdziwe API w środowisku testowym.
        using var factory = new CosmopoliteTestFactory(
            mariaDb.GetConnectionString(),
            mailpit.Hostname,
            mailpit.GetMappedPublicPort(1025));

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            await db.Database.MigrateAsync();
        }

        // 4. Łączymy się z HTTP API Mailpit.
        using var mailClient = new HttpClient
        {
            BaseAddress = new Uri(
                $"http://{mailpit.Hostname}:{mailpit.GetMappedPublicPort(8025)}")
        };

        // 5. Oczekiwane tłumaczenia.
        var languages = new[]
        {
            new
            {
                Code = "en",
                Subject = "Cosmopolite - email address confirmation",
                Title = "Your journey starts here.",
                CodeText = "Your verification code:"
            },
            new
            {
                Code = "pl",
                Subject = "Cosmopolite - potwierdź swój e-mail.",
                Title = "Twoja podróż zaczyna się tutaj.",
                CodeText = "Twój kod weryfikacyjny:"
            },
            new
            {
                Code = "es",
                Subject = "Cosmopolite - confirma tu correo electrónico",
                Title = "Tu viaje comienza aquí.",
                CodeText = "Tu código de verificación:"
            },
            new
            {
                Code = "pt-BR",
                Subject = "Cosmopolite - confirme seu e-mail",
                Title = "Sua jornada começa aqui.",
                CodeText = "Seu código de verificação:"
            }
        };

        // 6. Rejestrujemy cztery różne konta.
        foreach (var language in languages)
        {
            var email =
                $"locale-{language.Code}-{Guid.NewGuid():N}@example.com";

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                "/api/auth/register")
            {
                Content = JsonContent.Create(new
                {
                    email,
                    password = "TestPassword123!",
                    displayName = "Language Tester"
                })
            };

            request.Headers.AcceptLanguage.ParseAdd(language.Code);

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

            // 7. Odczytujemy ostatnią wiadomość z Mailpit.
            var plainText = await mailClient.GetStringAsync(
                "/view/latest.txt");

            var html = await mailClient.GetStringAsync(
                "/view/latest.html");

            var messageList = await mailClient.GetStringAsync(
                "/api/v1/messages");

            using var json = JsonDocument.Parse(messageList);

            var latest = json.RootElement
                .GetProperty("messages")[0];

            // 8. Sprawdzamy odbiorcę.
            Assert.Equal(
                email,
                latest.GetProperty("To")[0]
                    .GetProperty("Address")
                    .GetString());

            // 9. Sprawdzamy temat.
            Assert.Equal(
                language.Subject,
                latest.GetProperty("Subject").GetString());

            // 10. Sprawdzamy przetłumaczone treści.
            var decodedHtml = WebUtility.HtmlDecode(html);
            
            Assert.Contains(language.Title, decodedHtml);
            Assert.Contains(language.CodeText, plainText);

            // 11. Sprawdzamy język dokumentu HTML.
            Assert.Contains(
                $"lang=\"{language.Code}\"",
                html);

            // 12. Sprawdzamy obecność sześciocyfrowego PIN-u.
            var pinMatch = Regex.Match(
                plainText,
                Regex.Escape(language.CodeText) + @"\s*(\d{6})");

            Assert.True(
                pinMatch.Success,
                $"PIN not found for language {language.Code}");
        }
    }
}
