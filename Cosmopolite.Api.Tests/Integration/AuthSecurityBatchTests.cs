
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AuthSecurityBatchTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private const string Password = "TestPassword123!";

    private readonly AuthSecurityEnvironment _environment;

    public AuthSecurityBatchTests(
        AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    private static HttpClient NewClient(
        CosmopoliteTestFactory factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
    }
    
    private sealed record TestRegistration(
        Guid UserId,
        string VerificationToken
    );

    private static async Task<(TestRegistration Data, string Email)>
        RegisterAsync(
            CosmopoliteTestFactory factory,
            HttpClient client)
    {
        var email = $"batch-{Guid.NewGuid():N}@example.com";

        // 1. Standardowa rejestracja.
        using var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = Password,
                displayName = "Security Tester"
            });

        Assert.Equal(
            HttpStatusCode.Accepted,
            response.StatusCode);

        // 2. Pobieramy identyfikator utworzonego konta
        // z testowej bazy danych.
        Guid userId;

        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var user = await userManager.FindByEmailAsync(email);

            Assert.NotNull(user);

            userId = user.Id;
        }

        // 3. Wznawiamy sesję, aby uzyskać VerificationToken.
        using var resume = await client.PostAsJsonAsync(
            "/api/auth/resume-verification",
            new
            {
                email,
                password = Password
            });

        Assert.Equal(
            HttpStatusCode.OK,
            resume.StatusCode);

        var session = await resume.Content
            .ReadFromJsonAsync<ResumeVerificationResponse>();

        Assert.NotNull(session);

        // 4. Zwracamy dane potrzebne do testów.
        return (
            new TestRegistration(
                userId,
                session.VerificationToken
            ),
            email
        );
    }

    private static async Task<string> GetPinAsync(
        CosmopoliteTestFactory factory,
        Guid userId)
    {
        using var scope = factory.Services.CreateScope();

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await manager.FindByIdAsync(
            userId.ToString());

        Assert.NotNull(user);

        return await manager
            .GenerateEmailConfirmationTokenAsync(user);
    }

    private static async Task<ApplicationUser> GetUserAsync(
        CosmopoliteTestFactory factory,
        Guid userId)
    {
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        return await db.Users.AsNoTracking()
            .SingleAsync(u => u.Id == userId);
    }

    private static async Task<List<EmailVerificationSession>>
        GetSessionsAsync(
            CosmopoliteTestFactory factory,
            Guid userId)
    {
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        return await db.EmailVerificationSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .ToListAsync();
    }

    private static async Task<HttpStatusCode> ConfirmAsync(
        HttpClient client,
        string token,
        string code)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new
            {
                verificationToken = token,
                code
            });

        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> ResendAsync(
        HttpClient client,
        string token)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/resend-confirmation",
            new
            {
                verificationToken = token
            });

        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> ResumeStatusAsync(
        HttpClient client,
        string email,
        string password)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/resume-verification",
            new { email, password });

        return response.StatusCode;
    }

    private static async Task<ResumeVerificationResponse>
        ResumeSuccessAsync(
            HttpClient client,
            string email)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/resume-verification",
            new { email, password = Password });

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var data = await response.Content
            .ReadFromJsonAsync<ResumeVerificationResponse>();

        return Assert.IsType<ResumeVerificationResponse>(data);
    }

    private static string WrongPin(string validPin)
    {
        return validPin == "000000"
            ? "111111"
            : "000000";
    }

    // TEST 1
    [Fact]
    public async Task FiveWrongPins_ShouldLockAccount()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, _) = await RegisterAsync(factory, client);

        var validPin = await GetPinAsync(
            factory, account.UserId);

        var wrongPin = WrongPin(validPin);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(
                HttpStatusCode.BadRequest,
                await ConfirmAsync(
                    client,
                    account.VerificationToken,
                    wrongPin));
        }

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            await ConfirmAsync(
                client,
                account.VerificationToken,
                wrongPin));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(5, user.EmailConfirmationFailedAttempts);
        Assert.True(
            user.EmailConfirmationLockedUntilUtc > DateTime.UtcNow);

        // Nowy host = świeży limiter HTTP,
        // ale ta sama MariaDB i aktywna blokada konta.
        using var freshFactory = _environment.NewFactory();
        using var freshClient = NewClient(freshFactory);

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            await ConfirmAsync(
                freshClient,
                account.VerificationToken,
                validPin));

        user = await GetUserAsync(factory, account.UserId);
        Assert.False(user.EmailConfirmed);
    }

    // TEST 2
    [Fact]
    public async Task FiveWrongPasswords_ShouldLockResume()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, email) = await RegisterAsync(factory, client);

        using var attemptsFactory = _environment.NewFactory();
        using var attemptsClient = NewClient(attemptsFactory);
        
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                await ResumeStatusAsync(
                    attemptsClient,
                    email,
                    "IncorrectPassword123!"));
        }

        var user = await GetUserAsync(factory, account.UserId);

        Assert.True(
            user.LockoutEnd > DateTimeOffset.UtcNow);

        using var freshFactory = _environment.NewFactory();
        using var freshClient = NewClient(freshFactory);

        // Poprawne hasło nie omija aktywnej blokady.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await ResumeStatusAsync(
                freshClient,
                email,
                Password));

        var sessions = await GetSessionsAsync(
            factory, account.UserId);

        Assert.Equal(2, sessions.Count);

        Assert.Single(sessions.Where(s => s.RevokedAtUtc is null));
        
        Assert.Single(sessions.Where(s => s.RevokedAtUtc is not null));
    }

    // TEST 3
    [Fact]
    public async Task Resume_ShouldRotateTokenAndPreserveLimits()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, email) = await RegisterAsync(factory, client);

        // Symulacja istniejących prób PIN-u i resend.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var windowStart = DateTime.UtcNow;

            await db.Users
                .Where(u => u.Id == account.UserId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        u => u.EmailConfirmationFailedAttempts, 2)
                    .SetProperty(
                        u => u.EmailConfirmationResendCount, 2)
                    .SetProperty(
                        u => u.EmailConfirmationResendWindowStartUtc,
                        (DateTime?)windowStart));
        }

        var resumed = await ResumeSuccessAsync(client, email);

        Assert.NotEqual(
            account.VerificationToken,
            resumed.VerificationToken);

        Assert.Equal(64, resumed.VerificationToken.Length);
        Assert.True(resumed.ExpiresAtUtc > DateTime.UtcNow);

        var sessions = await GetSessionsAsync(
            factory, account.UserId);

        Assert.Equal(3, sessions.Count);
        
        Assert.Single(sessions.Where(s => s.RevokedAtUtc is null));
        
        Assert.Equal(2, sessions.Count(s => s.RevokedAtUtc is not null));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(2, user.EmailConfirmationFailedAttempts);
        Assert.Equal(2, user.EmailConfirmationResendCount);

        // Stary token nie działa po wznowieniu.
        var pin = await GetPinAsync(factory, account.UserId);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await ConfirmAsync(
                client,
                account.VerificationToken,
                pin));
    }

    // TEST 4
    [Fact]
    public async Task Resume_ShouldRejectAlreadyConfirmedAccount()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, email) = await RegisterAsync(factory, client);
        var pin = await GetPinAsync(factory, account.UserId);

        Assert.Equal(
            HttpStatusCode.OK,
            await ConfirmAsync(
                client,
                account.VerificationToken,
                pin));

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await ResumeStatusAsync(client, email, Password));

        var sessions = await GetSessionsAsync(
            factory, account.UserId);

        Assert.Equal(2, sessions.Count);
        
        Assert.All(sessions, session => Assert.NotNull(session.RevokedAtUtc));
    }

    // TEST 5
    [Fact]
    public async Task Resend_ShouldRespectThreeAttemptsPerAccount()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, _) = await RegisterAsync(factory, client);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(
                HttpStatusCode.OK,
                await ResendAsync(
                    client,
                    account.VerificationToken));
        }

        // Czwarty request blokuje limiter IP.
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            await ResendAsync(
                client,
                account.VerificationToken));

        using var freshFactory = _environment.NewFactory();
        using var freshClient = NewClient(freshFactory);

        // Middleware ma świeży limit,
        // ale limit konta w bazie nadal obowiązuje.
        Assert.Equal(
            HttpStatusCode.OK,
            await ResendAsync(
                freshClient,
                account.VerificationToken));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(3, user.EmailConfirmationResendCount);
        Assert.NotNull(user.EmailConfirmationResendWindowStartUtc);
    }

    // TEST 6
    [Fact]
    public async Task Resend_ShouldIgnoreInvalidExpiredAndRevokedSessions()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, _) = await RegisterAsync(factory, client);

        var unknownToken = Convert.ToHexString(
            RandomNumberGenerator.GetBytes(32));

        Assert.Equal(
            HttpStatusCode.OK,
            await ResendAsync(client, unknownToken));

        // Wygaszenie sesji bez czekania 24 godzin.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            await db.EmailVerificationSessions
                .Where(s => s.UserId == account.UserId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        s => s.ExpiresAtUtc,
                        DateTime.UtcNow.AddMinutes(-1)));
        }

        Assert.Equal(
            HttpStatusCode.OK,
            await ResendAsync(
                client,
                account.VerificationToken));

        // Przywróć ważność, ale unieważnij token.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var now = DateTime.UtcNow;

            await db.EmailVerificationSessions
                .Where(s => s.UserId == account.UserId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        s => s.ExpiresAtUtc,
                        now.AddHours(1))
                    .SetProperty(
                        s => s.RevokedAtUtc,
                        (DateTime?)now));
        }

        Assert.Equal(
            HttpStatusCode.OK,
            await ResendAsync(
                client,
                account.VerificationToken));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(0, user.EmailConfirmationResendCount);
    }

    // TEST 7
    [Fact]
    public async Task ConcurrentCorrectPins_ShouldConfirmOnlyOnce()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, _) = await RegisterAsync(factory, client);
        var pin = await GetPinAsync(factory, account.UserId);

        // Dwa żądania uruchomione jednocześnie.
        var responses = await Task.WhenAll(
            ConfirmAsync(client, account.VerificationToken, pin),
            ConfirmAsync(client, account.VerificationToken, pin));

        Assert.Single(
            responses.Where(s => s == HttpStatusCode.OK));

        Assert.Single(
            responses.Where(s => s == HttpStatusCode.BadRequest));

        var user = await GetUserAsync(factory, account.UserId);
        Assert.True(user.EmailConfirmed);

        var sessions = await GetSessionsAsync(
            factory, account.UserId);

        Assert.All(
            sessions,
            s => Assert.NotNull(s.RevokedAtUtc));
    }

    // TEST 8
    [Fact]
    public async Task ConcurrentWrongPins_ShouldCountBothAttempts()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, _) = await RegisterAsync(factory, client);
        var pin = await GetPinAsync(factory, account.UserId);

        var wrongPin = WrongPin(pin);

        var responses = await Task.WhenAll(
            ConfirmAsync(
                client, account.VerificationToken, wrongPin),
            ConfirmAsync(
                client, account.VerificationToken, wrongPin));

        Assert.All(
            responses,
            status => Assert.Equal(
                HttpStatusCode.BadRequest,
                status));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(2, user.EmailConfirmationFailedAttempts);
        Assert.False(user.EmailConfirmed);
    }

    // TEST 9
    [Fact]
    public async Task ConcurrentResume_ShouldLeaveOneActiveSession()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, email) = await RegisterAsync(factory, client);

        var results = await Task.WhenAll(
            ResumeSuccessAsync(client, email),
            ResumeSuccessAsync(client, email));

        Assert.NotEqual(
            results[0].VerificationToken,
            results[1].VerificationToken);

        var sessions = await GetSessionsAsync(
            factory, account.UserId);

        // Pierwotna sesja + dwa wznowienia.
        Assert.Equal(4, sessions.Count);

        // Tylko ostatnia sesja może pozostać aktywna.
        Assert.Single(
            sessions.Where(s => s.RevokedAtUtc is null));

        Assert.Equal(
            3,
            sessions.Count(s => s.RevokedAtUtc is not null));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.False(user.EmailConfirmed);
    }

    // TEST 10
    [Fact]
    public async Task ConcurrentResends_ShouldRespectAccountLimit()
    {
        using var factory = _environment.NewFactory();
        using var client = NewClient(factory);

        var (account, _) = await RegisterAsync(factory, client);

        var results = await Task.WhenAll(
            ResendAsync(client, account.VerificationToken),
            ResendAsync(client, account.VerificationToken),
            ResendAsync(client, account.VerificationToken));

        Assert.All(
            results,
            status => Assert.Equal(HttpStatusCode.OK, status));

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(3, user.EmailConfirmationResendCount);
        Assert.NotNull(user.EmailConfirmationResendWindowStartUtc);
    }
}
