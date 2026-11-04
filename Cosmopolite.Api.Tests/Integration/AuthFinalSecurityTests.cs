
using System.Net;
using System.Net.Http.Json;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AuthFinalSecurityTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private const string Password = "TestPassword123!";

    private readonly AuthSecurityEnvironment _environment;

    public AuthFinalSecurityTests(AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    private static HttpClient Client(CosmopoliteTestFactory factory)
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
            HttpClient client,
            string? email = null)
    {
        email ??= $"final-{Guid.NewGuid():N}@example.com";

        // 1. Tworzymy konto przez nowy Register().
        using var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = Password,
                displayName = "Final Security Tester"
            });

        Assert.Equal(
            HttpStatusCode.Accepted,
            response.StatusCode);

        // 2. Pobieramy identyfikator z testowej MariaDB.
        Guid userId;

        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var user = await userManager.FindByEmailAsync(email);

            Assert.NotNull(user);

            userId = user.Id;
        }

        // 3. Uzyskujemy VerificationToken przez wznowienie.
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

        var user = await manager.FindByIdAsync(userId.ToString());

        Assert.NotNull(user);

        return await manager.GenerateEmailConfirmationTokenAsync(user);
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

    private static async Task<HttpResponseMessage> ConfirmAsync(
        HttpClient client, string token, string pin)
    {
        return await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new { verificationToken = token, code = pin });
    }

    private static async Task<HttpResponseMessage> ResendAsync(
        HttpClient client, string token)
    {
        return await client.PostAsJsonAsync(
            "/api/auth/resend-confirmation",
            new { verificationToken = token });
    }

    private static async Task<HttpResponseMessage> ResumeAsync(
        HttpClient client, string email)
    {
        return await client.PostAsJsonAsync(
            "/api/auth/resume-verification",
            new { email, password = Password });
    }

    // TEST 1
    [Fact]
    public async Task ConcurrentConfirmAndResume_ShouldRemainConsistent()
    {
        using var factory = _environment.NewFactory();
        using var client = Client(factory);

        var (account, email) = await RegisterAsync(factory, client);
        var pin = await GetPinAsync(factory, account.UserId);

        var confirmTask = ConfirmAsync(
            client, account.VerificationToken, pin);

        var resumeTask = ResumeAsync(client, email);

        await Task.WhenAll(confirmTask, resumeTask);

        using var confirmation = await confirmTask;
        using var resume = await resumeTask;

        var user = await GetUserAsync(factory, account.UserId);
        var sessions = await GetSessionsAsync(factory, account.UserId);

        var active = sessions
            .Where(s => s.RevokedAtUtc is null &&
                        s.ExpiresAtUtc > DateTime.UtcNow)
            .ToList();

        // Nie mogą jednocześnie zakończyć się sukcesem.
        Assert.False(
            confirmation.StatusCode == HttpStatusCode.OK &&
            resume.StatusCode == HttpStatusCode.OK);

        if (user.EmailConfirmed)
        {
            // Potwierdzanie wygrało wyścig.
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, resume.StatusCode);
            Assert.Empty(active);
        }
        else
        {
            // Wznowienie wygrało wyścig.
            Assert.Equal(HttpStatusCode.BadRequest, confirmation.StatusCode);
            Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
            Assert.Single(active);
        }
    }

    // TEST 2
    [Fact]
    public async Task ConcurrentConfirmAndResend_ShouldNotLeaveActiveSession()
    {
        using var factory = _environment.NewFactory();
        using var client = Client(factory);

        var (account, _) = await RegisterAsync(factory, client);
        var pin = await GetPinAsync(factory, account.UserId);

        var confirmTask = ConfirmAsync(
            client, account.VerificationToken, pin);

        var resendTask = ResendAsync(
            client, account.VerificationToken);

        await Task.WhenAll(confirmTask, resendTask);

        using var confirmation = await confirmTask;
        using var resend = await resendTask;

        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);

        var user = await GetUserAsync(factory, account.UserId);
        var sessions = await GetSessionsAsync(factory, account.UserId);

        Assert.True(user.EmailConfirmed);

        Assert.All(sessions, s =>
            Assert.NotNull(s.RevokedAtUtc));

        // Resend może wykonać się przed potwierdzeniem albo po nim.
        Assert.InRange(user.EmailConfirmationResendCount, 0, 1);
    }

    // TEST 3
    [Fact]
    public async Task ExpiredPinLock_ShouldAllowCorrectConfirmation()
    {
        using var factory = _environment.NewFactory();
        using var client = Client(factory);

        var (account, _) = await RegisterAsync(factory, client);
        var pin = await GetPinAsync(factory, account.UserId);

        // Symulujemy blokadę, która właśnie wygasła.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            await db.Users
                .Where(u => u.Id == account.UserId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        u => u.EmailConfirmationFailedAttempts, 5)
                    .SetProperty(
                        u => u.EmailConfirmationLockedUntilUtc,
                        (DateTime?)DateTime.UtcNow.AddMinutes(-1)));
        }

        using var response = await ConfirmAsync(
            client, account.VerificationToken, pin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var user = await GetUserAsync(factory, account.UserId);

        Assert.True(user.EmailConfirmed);
        Assert.Equal(0, user.EmailConfirmationFailedAttempts);
        Assert.Null(user.EmailConfirmationLockedUntilUtc);
    }

    // TEST 4
    [Fact]
    public async Task ExpiredResendWindow_ShouldStartNewWindow()
    {
        using var factory = _environment.NewFactory();
        using var client = Client(factory);

        var (account, _) = await RegisterAsync(factory, client);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            await db.Users
                .Where(u => u.Id == account.UserId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        u => u.EmailConfirmationResendCount, 3)
                    .SetProperty(
                        u => u.EmailConfirmationResendWindowStartUtc,
                        (DateTime?)DateTime.UtcNow.AddMinutes(-16)));
        }

        var before = DateTime.UtcNow;

        using var response = await ResendAsync(
            client, account.VerificationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(1, user.EmailConfirmationResendCount);
        Assert.True(
            user.EmailConfirmationResendWindowStartUtc >= before);
    }

    // TEST 5
    [Fact]
    public async Task Resume_ShouldNotResetExhaustedResendLimit()
    {
        using var factory = _environment.NewFactory();
        using var client = Client(factory);

        var (account, email) = await RegisterAsync(factory, client);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            await db.Users
                .Where(u => u.Id == account.UserId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        u => u.EmailConfirmationResendCount, 3)
                    .SetProperty(
                        u => u.EmailConfirmationResendWindowStartUtc,
                        (DateTime?)DateTime.UtcNow));
        }

        using var resume = await ResumeAsync(client, email);

        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);

        var data = await resume.Content
            .ReadFromJsonAsync<ResumeVerificationResponse>();

        Assert.NotNull(data);

        // Próbujemy obejść limit przez uzyskanie nowego tokenu.
        using var resend = await ResendAsync(
            client, data.VerificationToken);

        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);

        var user = await GetUserAsync(factory, account.UserId);

        Assert.Equal(3, user.EmailConfirmationResendCount);

        var sessions = await GetSessionsAsync(factory, account.UserId);

        Assert.Single(sessions.Where(s => s.RevokedAtUtc is null));
    }

    // TEST 6
    [Fact]
    public async Task SmtpFailureDuringRegistration_ShouldPreserveAccountAndSession()
    {
        // ARRANGE
        using var factory = _environment.NewFactoryWithBrokenSmtp();
        using var client = Client(factory);

        var email = $"smtp-failure-{Guid.NewGuid():N}@example.com";

        // ACT — rejestracja przy niedziałającym SMTP.
        using var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = Password,
                displayName = "SMTP Failure Tester"
            });

        // API nie ujawnia awarii SMTP użytkownikowi.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        // ASSERT — konto musi pozostać zapisane.
        using var scope = factory.Services.CreateScope();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.False(user.EmailConfirmed);

        // Hasło zostało prawidłowo zapisane.
        Assert.True(await userManager.CheckPasswordAsync(
            user,
            Password));

        // Sprawdzamy sesję utworzoną przez rejestrację.
        var sessions = await GetSessionsAsync(factory, user.Id);

        var session = Assert.Single(sessions);

        Assert.Null(session.RevokedAtUtc);
        Assert.True(session.ExpiresAtUtc > DateTime.UtcNow);

        // W bazie znajduje się 64-znakowy skrót tokenu.
        Assert.Matches("^[A-Fa-f0-9]{64}$", session.TokenHash);
    }


    // TEST 7
    [Fact]
    public async Task SmtpFailureDuringResend_ShouldRetainAttemptCount()
    {
        // Rejestracja z działającym SMTP.
        using var goodFactory = _environment.NewFactory();
        using var goodClient = Client(goodFactory);

        var (account, _) = await RegisterAsync(goodFactory, goodClient);

        // Ponowna wysyłka przez niedziałający SMTP.
        using var brokenFactory = _environment.NewFactoryWithBrokenSmtp();
        using var brokenClient = Client(brokenFactory);

        using var resend = await ResendAsync(
            brokenClient, account.VerificationToken);

        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);

        var user = await GetUserAsync(goodFactory, account.UserId);

        // Próba liczy się nawet wtedy, gdy SMTP zawiedzie.
        Assert.Equal(1, user.EmailConfirmationResendCount);
        Assert.False(user.EmailConfirmed);
    }

    // TEST 8
    [Fact]
    public async Task ConcurrentRegistration_ShouldNotCreateDuplicateAccount()
    {
        using var factory = _environment.NewFactory();
        using var clientA = Client(factory);
        using var clientB = Client(factory);

        var email = $"duplicate-{Guid.NewGuid():N}@example.com";

        var request = new
        {
            email,
            password = Password,
            displayName = "Duplicate Tester"
        };

        var firstTask = clientA.PostAsJsonAsync(
            "/api/auth/register", request);

        var secondTask = clientB.PostAsJsonAsync(
            "/api/auth/register", request);

        await Task.WhenAll(firstTask, secondTask);

        using var first = await firstTask;
        using var second = await secondTask;

        var statuses = new[]
        {
            first.StatusCode,
            second.StatusCode
        };

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.Accepted, status));
        
        var firstBody = await first.Content.ReadAsStringAsync();
        var secondBody = await second.Content.ReadAsStringAsync();
        
        Assert.Equal(firstBody, secondBody);

        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var users = await db.Users
            .AsNoTracking()
            .Where(u => u.Email == email)
            .ToListAsync();

        Assert.Single(users);

        var sessions = await db.EmailVerificationSessions
            .AsNoTracking()
            .Where(s => s.UserId == users[0].Id)
            .ToListAsync();

        Assert.Single(sessions);
    }
}
