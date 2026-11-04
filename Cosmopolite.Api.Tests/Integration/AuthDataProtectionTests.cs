
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AuthDataProtectionTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private const string Password = "TestPassword123!";

    private readonly AuthSecurityEnvironment _environment;

    public AuthDataProtectionTests(
        AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    private static HttpClient CreateClient(
        CosmopoliteTestFactory factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "cosmopolite-dp-tests",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task<string> CreateUserAsync(
        CosmopoliteTestFactory factory)
    {
        using var scope = factory.Services.CreateScope();

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email =
            $"dp-{Guid.NewGuid():N}@example.com";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };

        var result = await manager.CreateAsync(
            user,
            Password);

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
                deviceName = "Data Protection Test",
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
                "Bearer",
                accessToken);

        using var response =
            await client.SendAsync(request);

        return response.StatusCode;
    }

    // TEST 1
    // Nowa instancja API z tymi samymi kluczami.
    [Fact]
    public async Task SameKeys_AfterRestart_ShouldPreserveTokens()
    {
        var keysDirectory = CreateTemporaryDirectory();

        try
        {
            SessionTokens original;

            // Pierwsza instancja backendu.
            using (var factory =
                   _environment.NewFactory(keysDirectory))
            using (var client = CreateClient(factory))
            {
                var email = await CreateUserAsync(factory);

                original = await LoginAsync(client, email);

                Assert.Equal(
                    HttpStatusCode.OK,
                    await MeStatusAsync(
                        client,
                        original.AccessToken));
            }

            // Sprawdzamy fizyczne zapisanie kluczy.
            var keyFiles = Directory.GetFiles(
                keysDirectory,
                "key-*.xml");

            Assert.NotEmpty(keyFiles);

            // Druga instancja — ta sama MariaDB
            // i ten sam katalog Data Protection.
            using (var factory =
                   _environment.NewFactory(keysDirectory))
            using (var client = CreateClient(factory))
            {
                // Stary access token nadal działa.
                Assert.Equal(
                    HttpStatusCode.OK,
                    await MeStatusAsync(
                        client,
                        original.AccessToken));

                // Refresh token również działa.
                using var refresh =
                    await client.PostAsJsonAsync(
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
                        client,
                        replacement.AccessToken));
            }
        }
        finally
        {
            Directory.Delete(
                keysDirectory,
                recursive: true);
        }
    }

    // TEST 2
    // Nowa instancja z innymi kluczami.
    [Fact]
    public async Task DifferentKeys_ShouldRejectOldAccessToken()
    {
        var root = CreateTemporaryDirectory();

        var keysA = Path.Combine(root, "keys-A");
        var keysB = Path.Combine(root, "keys-B");

        Directory.CreateDirectory(keysA);
        Directory.CreateDirectory(keysB);

        try
        {
            SessionTokens original;

            // Logowanie z kluczami A.
            using (var factory =
                   _environment.NewFactory(keysA))
            using (var client = CreateClient(factory))
            {
                var email = await CreateUserAsync(factory);

                original = await LoginAsync(client, email);

                Assert.Equal(
                    HttpStatusCode.OK,
                    await MeStatusAsync(
                        client,
                        original.AccessToken));
            }

            // Nowa instancja z kluczami B.
            // Korzysta z tej samej MariaDB.
            using (var factory =
                   _environment.NewFactory(keysB))
            using (var client = CreateClient(factory))
            {
                // Stary access token jest nieczytelny
                // dla instancji z innymi kluczami.
                Assert.Equal(
                    HttpStatusCode.Unauthorized,
                    await MeStatusAsync(
                        client,
                        original.AccessToken));

                // Nasz własny refresh token nie korzysta
                // z Data Protection, więc nadal może
                // odnowić aktywną sesję.
                using var refresh =
                    await client.PostAsJsonAsync(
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

                // Nowy access token powstaje
                // z wykorzystaniem kluczy B.
                Assert.Equal(
                    HttpStatusCode.OK,
                    await MeStatusAsync(
                        client,
                        replacement.AccessToken));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
