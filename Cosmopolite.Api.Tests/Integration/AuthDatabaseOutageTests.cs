
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AuthDatabaseOutageTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private const string Password = "TestPassword123!";

    private readonly AuthSecurityEnvironment _environment;

    public AuthDatabaseOutageTests(
        AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    private static async Task<string> CreateUserAsync(
        CosmopoliteTestFactory factory)
    {
        using var scope = factory.Services.CreateScope();

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email = $"outage-{Guid.NewGuid():N}@example.com";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };

        var result = await manager.CreateAsync(
            user, Password);

        Assert.True(
            result.Succeeded,
            string.Join("; ",
                result.Errors.Select(x => x.Description)));

        return email;
    }

    private static async Task<SessionTokens> LoginAsync(
        HttpClient client,
        string email)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new
            {
                email,
                password = Password,
                deviceName = "Database Outage Test",
                platform = "iOS",
                operatingSystem = "iOS Test",
                appVersion = "1.0.0"
            });

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var tokens = await response.Content
            .ReadFromJsonAsync<SessionTokens>();

        return Assert.IsType<SessionTokens>(tokens);
    }

    private static async Task<HttpStatusCode> MeStatusAsync(
        HttpClient client,
        string accessToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/auth/me");

        request.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", accessToken);

        using var response = await client.SendAsync(request);

        return response.StatusCode;
    }

    // TestServer może przekazać wyjątek bazy bezpośrednio
    // zamiast zamienić go na odpowiedź HTTP 500.
    private static bool IsDatabaseFailure(Exception exception)
    {
        if (exception is DbException or SocketException)
        {
            return true;
        }

        if (exception is AggregateException aggregate)
        {
            return aggregate.InnerExceptions.Any(
                IsDatabaseFailure);
        }

        return exception.InnerException is not null &&
               IsDatabaseFailure(exception.InnerException);
    }

    private static async Task AssertUnavailableAsync(
        Func<Task<HttpResponseMessage>> send)
    {
        try
        {
            using var response = await send();

            // Awaria bazy nie może dawać poprawnej
            // odpowiedzi ani wystawiać tokenów.
            Assert.True(
                (int)response.StatusCode >= 500,
                $"Expected server error, got " +
                $"{(int)response.StatusCode}");
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            // W testowym hoście wyjątek połączenia
            // może zostać przekazany bezpośrednio.
        }
    }

    
[Fact]
public async Task DatabaseOutage_ShouldFailClosedAndRecover()
{
    // Wspólne klucze Data Protection dla obu instancji API.
    var keysDirectory = Path.Combine(
        Path.GetTempPath(),
        "cosmopolite-outage-tests",
        Guid.NewGuid().ToString("N"));

    Directory.CreateDirectory(keysDirectory);

    try
    {
        SessionTokens original;
        string email;

        // PIERWSZA INSTANCJA API
        using (var factory =
               _environment.NewFactory(keysDirectory))
        using (var client = factory.CreateClient(
                   new WebApplicationFactoryClientOptions
                   {
                       BaseAddress =
                           new Uri("https://localhost")
                   }))
        {
            email = await CreateUserAsync(factory);
            original = await LoginAsync(client, email);

            // Przed awarią sesja działa.
            Assert.Equal(
                HttpStatusCode.OK,
                await MeStatusAsync(
                    client, original.AccessToken));

            var stopAttempted = false;

            try
            {
                // Wyłączamy testową MariaDB.
                stopAttempted = true;
                await _environment.StopMariaDbAsync();

                // LOGIN nie może wydać tokenów.
                await AssertUnavailableAsync(
                    () => client.PostAsJsonAsync(
                        "/api/auth/login",
                        new
                        {
                            email,
                            password = Password
                        }));

                // REFRESH nie może odnowić tokenów.
                await AssertUnavailableAsync(
                    () => client.PostAsJsonAsync(
                        "/api/auth/refresh",
                        new
                        {
                            refreshToken =
                                original.RefreshToken
                        }));

                // ME nie może udostępnić danych
                // bez kontroli sesji w MariaDB.
                await AssertUnavailableAsync(() =>
                {
                    var request = new HttpRequestMessage(
                        HttpMethod.Get,
                        "/api/auth/me");

                    request.Headers.Authorization =
                        new AuthenticationHeaderValue(
                            "Bearer",
                            original.AccessToken);

                    return client.SendAsync(request);
                });
            }
            finally
            {
                // Przywracamy testową MariaDB.
                if (stopAttempted)
                {
                    await _environment.StartMariaDbAsync();
                }
            }
        }

        // DRUGA INSTANCJA API
        // Nowa fabryka pobiera aktualny connection string.
        // Klucze Data Protection pozostają takie same.
        using (var recoveredFactory =
               _environment.NewFactory(keysDirectory))
        using (var recoveredClient =
               recoveredFactory.CreateClient(
                   new WebApplicationFactoryClientOptions
                   {
                       BaseAddress =
                           new Uri("https://localhost")
                   }))
        {
            // Poprzedni access token nadal działa.
            Assert.Equal(
                HttpStatusCode.OK,
                await MeStatusAsync(
                    recoveredClient,
                    original.AccessToken));

            // Niewykorzystany refresh token
            // pozwala odnowić sesję.
            using var refresh =
                await recoveredClient.PostAsJsonAsync(
                    "/api/auth/refresh",
                    new
                    {
                        refreshToken =
                            original.RefreshToken
                    });

            Assert.Equal(
                HttpStatusCode.OK,
                refresh.StatusCode);

            var replacement =
                await refresh.Content
                    .ReadFromJsonAsync<SessionTokens>();

            Assert.NotNull(replacement);

            // Nowy access token także działa.
            Assert.Equal(
                HttpStatusCode.OK,
                await MeStatusAsync(
                    recoveredClient,
                    replacement.AccessToken));
        }
    }
    finally
    {
        // Sprzątamy tymczasowe klucze testowe.
        if (Directory.Exists(keysDirectory))
        {
            Directory.Delete(
                keysDirectory,
                recursive: true);
        }
    }
}

}
