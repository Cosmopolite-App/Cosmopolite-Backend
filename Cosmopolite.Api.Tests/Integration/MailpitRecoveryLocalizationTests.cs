
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Cosmopolite.Api;
using Cosmopolite.Api.Services.Email;
using DotNet.Testcontainers.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class MailpitRecoveryLocalizationTests
{
    [Fact]
    public async Task RecoveryEmails_ShouldUseAllFourLanguages()
    {
        // 1. Uruchamiamy osobny serwer Mailpit.
        await using var mailpit =
            new ContainerBuilder("axllent/mailpit:v1.27.4")
                .WithPortBinding(1025, true)
                .WithPortBinding(8025, true)
                .WithWaitStrategy(
                    Wait.ForUnixContainer()
                        .UntilHttpRequestIsSucceeded(request =>
                            request.ForPort(8025)
                                .ForPath("/api/v1/messages")))
                .Build();

        await mailpit.StartAsync();

        // 2. Konfigurujemy usługę SMTP.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Smtp:Host"] = mailpit.Hostname,
                ["Smtp:Port"] =
                    mailpit.GetMappedPublicPort(1025).ToString(),
                ["Smtp:FromEmail"] = "test@cosmopolite.local",
                ["Smtp:FromName"] = "Cosmopolite Tests",
                ["RegistrationRecovery:Url"] =
                    "https://example.com/recover-registration"
            })
            .Build();

        // 3. Uruchamiamy prawdziwy system lokalizacji.
        using var services = new ServiceCollection()
            .AddLogging()
            .AddLocalization(options =>
                options.ResourcesPath = "Resources")
            .BuildServiceProvider();

        var texts = services
            .GetRequiredService<IStringLocalizer<EmailMessages>>();

        var sender = new SmtpConfirmationEmailSender(
            configuration,
            texts);

        // 4. Przygotowujemy klienta API Mailpit.
        using var mailClient = new HttpClient
        {
            BaseAddress = new Uri(
                $"http://{mailpit.Hostname}:" +
                $"{mailpit.GetMappedPublicPort(8025)}")
        };

        // 5. Oczekiwane tłumaczenia.
        var languages = new[]
        {
            (
                Code: "en",
                Subject: "Cosmopolite — complete your registration",
                Title: "Let's start your journey fresh.",
                Button: "Start my registration"
            ),
            (
                Code: "pl",
                Subject: "Cosmopolite — dokończ rejestrację",
                Title: "Rozpocznij swoją podróż od nowa.",
                Button: "Rozpocznij moją rejestrację"
            ),
            (
                Code: "es",
                Subject: "Cosmopolite — completa tu registro",
                Title: "Comencemos tu viaje desde cero.",
                Button: "Iniciar mi registro"
            ),
            (
                Code: "pt-BR",
                Subject: "Cosmopolite — conclua seu cadastro",
                Title: "Vamos recomeçar sua jornada.",
                Button: "Iniciar meu cadastro"
            )
        };

        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            // 6. Testujemy każdy język.
            foreach (var language in languages)
            {
                var culture = CultureInfo.GetCultureInfo(
                    language.Code);

                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;

                var email =
                    $"recovery-{language.Code}@example.com";

                var token = Convert.ToHexString(
                    RandomNumberGenerator.GetBytes(32));

                // 7. Wysyłamy rzeczywistą wiadomość.
                await sender.SendRegistrationRecoveryAsync(
                    email,
                    token,
                    CancellationToken.None);

                // 8. Odczytujemy wiadomość z Mailpit.
                var html = await mailClient.GetStringAsync(
                    "/view/latest.html");

                var plainText = await mailClient.GetStringAsync(
                    "/view/latest.txt");

                var response = await mailClient.GetStringAsync(
                    "/api/v1/messages");

                using var json = JsonDocument.Parse(response);

                var latest = json.RootElement
                    .GetProperty("messages")[0];

                var decodedHtml = WebUtility.HtmlDecode(html);

                // 9. Weryfikujemy wynik.
                Assert.Equal(
                    email,
                    latest.GetProperty("To")[0]
                        .GetProperty("Address")
                        .GetString());

                Assert.Equal(
                    language.Subject,
                    latest.GetProperty("Subject").GetString());

                Assert.Contains(language.Title, decodedHtml);
                Assert.Contains(language.Button, decodedHtml);

                Assert.Contains(
                    $"lang=\"{language.Code}\"",
                    html);

                Assert.Contains(token, plainText);
                Assert.Contains(token, decodedHtml);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }
}
