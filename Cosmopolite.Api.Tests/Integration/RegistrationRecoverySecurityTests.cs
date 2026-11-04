
using System.Net;
using System.Net.Http.Json;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class RegistrationRecoverySecurityTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private readonly AuthSecurityEnvironment _environment;

    public RegistrationRecoverySecurityTests(
        AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    [Fact]
    public async Task ValidRecovery_ShouldReplaceAccountAndInvalidateOldCredentials()
    {
        // ARRANGE — tworzymy środowisko.
        using var factory = _environment.NewFactory();

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        var email = $"recovery-{Guid.NewGuid():N}@example.com";

        const string oldPassword = "OldPassword123!";
        const string newPassword = "NewPassword456!";

        // 1. Ktoś rejestruje cudzy adres.
        using var registerResponse = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = oldPassword,
                displayName = "Previous User"
            });

        Assert.Equal(HttpStatusCode.Accepted, registerResponse.StatusCode);

        var oldUserId = await GetTestUserIdAsync(factory, email);

        // 2. Generujemy prawdziwy token odzyskiwania.
        // Zapisujemy go w testowej bazie MariaDB.
        string recoveryToken;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var tokenService = scope.ServiceProvider
                .GetRequiredService<RegistrationRecoveryTokenService>();

            var created = tokenService.CreateToken(
                oldUserId,
                DateTime.UtcNow);

            db.RegistrationRecoveryTokens.Add(created.Record);

            await db.SaveChangesAsync();

            recoveryToken = created.Token;
        }

        // ACT — właściciel odzyskuje adres.
        using var recoveryResponse = await client.PostAsJsonAsync(
            "/api/auth/complete-registration-recovery",
            new
            {
                token = recoveryToken,
                displayName = "Real Account Owner",
                newPassword
            });

        Assert.Equal(
            HttpStatusCode.OK,
            recoveryResponse.StatusCode);

        // ASSERT — sprawdzamy stan bazy po odzyskaniu.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var newUser = await userManager.FindByEmailAsync(email);

            Assert.NotNull(newUser);

            // Powstało zupełnie nowe konto.
            Assert.NotEqual(oldUserId, newUser.Id);

            // Nowy właściciel ma potwierdzony adres.
            Assert.True(newUser.EmailConfirmed);

            // Nowe hasło jest poprawne.
            Assert.True(await userManager.CheckPasswordAsync(
                newUser, newPassword));

            // Stare hasło nie działa.
            Assert.False(await userManager.CheckPasswordAsync(
                newUser, oldPassword));

            // Stare konto zostało usunięte.
            Assert.False(await db.Users.AnyAsync(
                u => u.Id == oldUserId));

            // Stare sesje PIN również.
            Assert.False(await db.EmailVerificationSessions.AnyAsync(
                s => s.UserId == oldUserId));

            // Stare tokeny odzyskiwania również.
            Assert.False(await db.RegistrationRecoveryTokens.AnyAsync(
                t => t.UserId == oldUserId));

            // Nowy profil nie dziedziczy starej nazwy.
            var profile = await db.UserProfiles
                .AsNoTracking()
                .SingleAsync(p => p.UserId == newUser.Id);

            Assert.Equal(
                "Real Account Owner",
                profile.DisplayName);
        }

        // 3. Próba ponownego wykorzystania tego samego linku.
        using var repeatedResponse = await client.PostAsJsonAsync(
            "/api/auth/complete-registration-recovery",
            new
            {
                token = recoveryToken,
                displayName = "Attacker",
                newPassword = "AttackerPassword123!"
            });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            repeatedResponse.StatusCode);
    }
    
    
    [Fact]
    public async Task RecoveryLink_CannotReplaceAnAlreadyConfirmedAccount()
    {
        // ARRANGE
        using var factory = _environment.NewFactory();

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        var email = $"confirmed-{Guid.NewGuid():N}@example.com";

        const string originalPassword = "OriginalPassword123!";
        const string attackerPassword = "AttackerPassword456!";

        // 1. Tworzymy niepotwierdzone konto.
        using var registrationResponse = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = originalPassword,
                displayName = "Original Owner"
            });

        Assert.Equal(HttpStatusCode.Accepted, registrationResponse.StatusCode);

        var originalUserId = await GetTestUserIdAsync(factory, email);

        string recoveryToken;
        string confirmationCode;

        // 2. Generujemy token odzyskiwania oraz kod PIN.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var tokenService = scope.ServiceProvider
                .GetRequiredService<RegistrationRecoveryTokenService>();

            var user = await userManager.FindByIdAsync(
                originalUserId.ToString());

            Assert.NotNull(user);

            confirmationCode =
                await userManager.GenerateEmailConfirmationTokenAsync(user);

            var created = tokenService.CreateToken(
                originalUserId,
                DateTime.UtcNow);

            db.RegistrationRecoveryTokens.Add(created.Record);

            await db.SaveChangesAsync();

            recoveryToken = created.Token;
        }

        using var resumeResponse = await client.PostAsJsonAsync(
            "/api/auth/resume-verification", new
            {
                email,
                password = originalPassword
            });
        
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);
        
        var resumed = await resumeResponse.Content.ReadFromJsonAsync<ResumeVerificationResponse>();
        
        Assert.NotNull(resumed);
        // ACT 1 — użytkownik potwierdza e-mail przez PIN.
        using var confirmationResponse = await client.PostAsJsonAsync(
            "/api/auth/confirm-email",
            new
            {
                verificationToken = resumed.VerificationToken,
                code = confirmationCode
            });

        Assert.Equal(
            HttpStatusCode.OK,
            confirmationResponse.StatusCode);

        // ACT 2 — ktoś próbuje wykorzystać stary link odzyskiwania.
        using var recoveryResponse = await client.PostAsJsonAsync(
            "/api/auth/complete-registration-recovery",
            new
            {
                token = recoveryToken,
                displayName = "Attacker",
                newPassword = attackerPassword
            });

        // ASSERT — odzyskiwanie musi być odrzucone.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            recoveryResponse.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var user = await userManager.FindByEmailAsync(email);

            Assert.NotNull(user);

            // Identyfikator konta nie może się zmienić.
            Assert.Equal(originalUserId, user.Id);

            // Konto pozostaje potwierdzone.
            Assert.True(user.EmailConfirmed);

            // Oryginalne hasło nadal działa.
            Assert.True(await userManager.CheckPasswordAsync(
                user, originalPassword));

            // Hasło atakującego nie działa.
            Assert.False(await userManager.CheckPasswordAsync(
                user, attackerPassword));

            // Profil nie został podmieniony.
            var profile = await db.UserProfiles
                .AsNoTracking()
                .SingleAsync(p => p.UserId == originalUserId);

            Assert.Equal("Original Owner", profile.DisplayName);

            // Konto nie zostało usunięte.
            Assert.True(await db.Users.AnyAsync(
                u => u.Id == originalUserId));
        }
    }
    
    [Fact]
    public async Task WeakPassword_ShouldRollbackAndKeepRecoveryLinkValid()
    {
        // ARRANGE
        using var factory = _environment.NewFactory();

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        var email = $"rollback-{Guid.NewGuid():N}@example.com";

        const string oldPassword = "OldPassword123!";
        const string weakPassword = "abc";
        const string newPassword = "NewPassword456!";

        // 1. Tworzymy niepotwierdzone konto.
        using var registrationResponse = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = oldPassword,
                displayName = "Original User"
            });

        Assert.Equal(HttpStatusCode.Accepted, registrationResponse.StatusCode);
        
        var originalUserId = await GetTestUserIdAsync(factory, email);

        string recoveryToken;
        Guid recoveryRecordId;

        // 2. Przygotowujemy prawdziwy token odzyskiwania.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var tokenService = scope.ServiceProvider
                .GetRequiredService<RegistrationRecoveryTokenService>();

            var created = tokenService.CreateToken(
                originalUserId,
                DateTime.UtcNow);

            recoveryToken = created.Token;
            recoveryRecordId = created.Record.Id;

            db.RegistrationRecoveryTokens.Add(created.Record);

            await db.SaveChangesAsync();
        }

        // ACT 1 — użytkownik podaje zbyt słabe hasło.
        using var weakResponse = await client.PostAsJsonAsync(
            "/api/auth/complete-registration-recovery",
            new
            {
                token = recoveryToken,
                displayName = "New User",
                newPassword = weakPassword
            });

        // Identity powinno odrzucić hasło.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            weakResponse.StatusCode);

        // ASSERT 1 — sprawdzamy, czy transakcja
        // rzeczywiście została wycofana.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var user = await userManager.FindByEmailAsync(email);

            Assert.NotNull(user);

            // Stary identyfikator pozostał bez zmian.
            Assert.Equal(originalUserId, user.Id);

            // Konto nadal jest niepotwierdzone.
            Assert.False(user.EmailConfirmed);

            // Stare hasło nadal działa.
            Assert.True(await userManager.CheckPasswordAsync(
                user, oldPassword));

            // Profil również pozostał bez zmian.
            var profile = await db.UserProfiles
                .AsNoTracking()
                .SingleAsync(p => p.UserId == originalUserId);

            Assert.Equal("Original User", profile.DisplayName);

            // Token nadal istnieje i nie został unieważniony.
            var recovery = await db.RegistrationRecoveryTokens
                .AsNoTracking()
                .SingleAsync(t => t.Id == recoveryRecordId);

            Assert.Null(recovery.ConsumedAtUtc);
            Assert.Null(recovery.RevokedAtUtc);
            Assert.True(recovery.ExpiresAtUtc > DateTime.UtcNow);
        }

        // ACT 2 — ponawiamy operację z poprawnym hasłem.
        using var correctResponse = await client.PostAsJsonAsync(
            "/api/auth/complete-registration-recovery",
            new
            {
                token = recoveryToken,
                displayName = "Real Owner",
                newPassword
            });

        Assert.Equal(
            HttpStatusCode.OK,
            correctResponse.StatusCode);

        // ASSERT 2 — odzyskiwanie zakończyło się poprawnie.
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var user = await userManager.FindByEmailAsync(email);

            Assert.NotNull(user);

            // Powstało nowe konto.
            Assert.NotEqual(originalUserId, user.Id);

            // E-mail został potwierdzony.
            Assert.True(user.EmailConfirmed);

            // Nowe hasło jest poprawne.
            Assert.True(await userManager.CheckPasswordAsync(
                user, newPassword));

            // Stare hasło nie daje dostępu.
            Assert.False(await userManager.CheckPasswordAsync(
                user, oldPassword));
        }
    }
    
    
    [Fact]
    public async Task ConcurrentRecoveryRequests_ShouldSucceedExactlyOnce()
    {
        // ARRANGE
        using var factory = _environment.NewFactory();

        using var clientA = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        using var clientB = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        var email = $"race-{Guid.NewGuid():N}@example.com";

        const string oldPassword = "OldPassword123!";
        const string passwordA = "NewPasswordA123!";
        const string passwordB = "NewPasswordB456!";

        // 1. Tworzymy niepotwierdzone konto.
        using var registerResponse = await clientA.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = oldPassword,
                displayName = "Original User"
            });

        Assert.Equal(HttpStatusCode.Accepted, registerResponse.StatusCode);

        var oldUserId = await GetTestUserIdAsync(factory, email);

        // 2. Tworzymy jeden token odzyskiwania.
        string recoveryToken;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var tokenService = scope.ServiceProvider
                .GetRequiredService<RegistrationRecoveryTokenService>();

            var created = tokenService.CreateToken(
                oldUserId,
                DateTime.UtcNow);

            recoveryToken = created.Token;

            db.RegistrationRecoveryTokens.Add(created.Record);

            await db.SaveChangesAsync();
        }

        // 3. Przygotowujemy wspólny sygnał startowy.
        var start = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<HttpResponseMessage> CompleteAsync(
            HttpClient client,
            string displayName,
            string password)
        {
            await start.Task;

            return await client.PostAsJsonAsync(
                "/api/auth/complete-registration-recovery",
                new
                {
                    token = recoveryToken,
                    displayName,
                    newPassword = password
                });
        }

        // 4. Przygotowujemy dwa konkurujące żądania.
        var taskA = CompleteAsync(
            clientA,
            "Owner A",
            passwordA);

        var taskB = CompleteAsync(
            clientB,
            "Owner B",
            passwordB);

        // ACT — uruchamiamy oba jednocześnie.
        start.SetResult(true);

        var responses = await Task.WhenAll(taskA, taskB);

        using var responseA = responses[0];
        using var responseB = responses[1];

        var statuses = new[]
        {
            responseA.StatusCode,
            responseB.StatusCode
        };

        // ASSERT 1 — dokładnie jedno żądanie wygrywa.
        Assert.True(
            statuses.Count(s => s == HttpStatusCode.OK) == 1 &&
            statuses.Count(s => s == HttpStatusCode.BadRequest) == 1,
            $"Unexpected statuses: {responseA.StatusCode}, {responseB.StatusCode}");

        // Ustalamy, które żądanie wygrało.
        var winnerIsA = responseA.StatusCode == HttpStatusCode.OK;

        var winningPassword = winnerIsA
            ? passwordA
            : passwordB;

        var losingPassword = winnerIsA
            ? passwordB
            : passwordA;

        var winningName = winnerIsA
            ? "Owner A"
            : "Owner B";

        // ASSERT 2 — sprawdzamy faktyczny stan MariaDB.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var normalizedEmail = userManager.NormalizeEmail(email);

            // Dokładnie jeden użytkownik z tym adresem.
            var user = await db.Users.SingleAsync(
                u => u.NormalizedEmail == normalizedEmail);

            // Nie jest to stare konto.
            Assert.NotEqual(oldUserId, user.Id);

            // Konto jest potwierdzone.
            Assert.True(user.EmailConfirmed);

            // Hasło zwycięskiego żądania działa.
            Assert.True(await userManager.CheckPasswordAsync(
                user,
                winningPassword));

            // Hasło przegranego żądania nie działa.
            Assert.False(await userManager.CheckPasswordAsync(
                user,
                losingPassword));

            // Stare hasło również nie działa.
            Assert.False(await userManager.CheckPasswordAsync(
                user,
                oldPassword));

            // Profil należy do zwycięskiego żądania.
            var profile = await db.UserProfiles
                .AsNoTracking()
                .SingleAsync(p => p.UserId == user.Id);

            Assert.Equal(winningName, profile.DisplayName);

            // Stare konto zostało usunięte.
            Assert.False(await db.Users.AnyAsync(
                u => u.Id == oldUserId));

            // Nie pozostały stare tokeny.
            Assert.False(
                await db.RegistrationRecoveryTokens.AnyAsync(
                    t => t.UserId == oldUserId));
        }
    }
    
    private static async Task<Guid> GetTestUserIdAsync(
        CosmopoliteTestFactory factory,
        string email)
    {
        using var scope = factory.Services.CreateScope();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);

        return user.Id;
    }
}
