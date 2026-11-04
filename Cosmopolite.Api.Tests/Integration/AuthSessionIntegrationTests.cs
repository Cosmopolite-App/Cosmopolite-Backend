using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Data;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Cosmopolite.Api.Data;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AuthSessionIntegrationTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private const string Password = "TestPassword123!";
    
    
    private sealed class SessionResponse
    {
        public Guid SessionId { get; set; }

        public string DeviceName { get; set; } = string.Empty;

        public bool IsCurrentSession { get; set; }
    }


    private readonly AuthSecurityEnvironment _environment;

    public AuthSessionIntegrationTests(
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

    private static async Task<string> CreateUserAsync(
        CosmopoliteTestFactory factory)
    {
        using var scope = factory.Services.CreateScope();

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email =
            $"session-{Guid.NewGuid():N}@example.com";

        // Konto potwierdzone bezpośrednio w testowej
        // bazie. Testujemy tutaj sesje, nie proces PIN.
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
        string email,
        string deviceName)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new
            {
                email,
                password = Password,
                deviceName,
                platform = "iOS",
                operatingSystem = "iOS Test",
                appVersion = "1.0.0"
            });

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var tokens = await response.Content
            .ReadFromJsonAsync<SessionTokens>();

        Assert.NotNull(tokens);
        Assert.False(
            string.IsNullOrWhiteSpace(tokens.AccessToken));
        Assert.False(
            string.IsNullOrWhiteSpace(tokens.RefreshToken));

        return tokens;
    }

    private static async Task<HttpResponseMessage>
        GetAuthorizedAsync(
            HttpClient client,
            string path,
            string accessToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, path);

        request.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", accessToken);

        return await client.SendAsync(request);
    }

    // TEST 1
    [Fact]
    public async Task RevokingIpadSession_ShouldKeepIphoneActive()
    {
        using var factory = _environment.NewFactory();
        using var client = CreateClient(factory);

        var email = await CreateUserAsync(factory);

        var iphone = await LoginAsync(
            client, email, "iPhone Test");

        var ipad = await LoginAsync(
            client, email, "iPad Test");

        // Pobieramy sesje z iPhone'a.
        using var sessionsResponse =
            await GetAuthorizedAsync(
                client,
                "/api/auth/sessions",
                iphone.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            sessionsResponse.StatusCode);

        
        var sessions = await sessionsResponse.Content
            .ReadFromJsonAsync<List<SessionResponse>>();


        Assert.NotNull(sessions);
        Assert.Equal(2, sessions.Count);

        var iphoneSession = Assert.Single(
            sessions.Where(s =>
                s.DeviceName == "iPhone Test"));

        var ipadSession = Assert.Single(
            sessions.Where(s =>
                s.DeviceName == "iPad Test"));

        Assert.True(iphoneSession.IsCurrentSession);
        Assert.False(ipadSession.IsCurrentSession);

        // Z iPhone'a wylogowujemy iPada.
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/auth/sessions/{ipadSession.SessionId}");

        request.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", iphone.AccessToken);

        using var revoke = await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.NoContent,
            revoke.StatusCode);

        // iPad nie może już korzystać z API.
        using var ipadMe = await GetAuthorizedAsync(
            client, "/api/auth/me", ipad.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            ipadMe.StatusCode);

        // iPad nie może odnowić tokenu.
        using var ipadRefresh = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken = ipad.RefreshToken });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            ipadRefresh.StatusCode);

        // iPhone pozostaje zalogowany.
        using var iphoneMe = await GetAuthorizedAsync(
            client, "/api/auth/me", iphone.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            iphoneMe.StatusCode);
    }

    // TEST 2
    [Fact]
    public async Task ReplayingOldRefreshToken_ShouldRevokeSession()
    {
        using var factory = _environment.NewFactory();
        using var client = CreateClient(factory);

        var email = await CreateUserAsync(factory);

        var original = await LoginAsync(
            client, email, "iPhone Replay Test");

        // Pierwsze odświeżenie jest poprawne.
        using var firstRefresh = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new
            {
                refreshToken = original.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.OK,
            firstRefresh.StatusCode);

        var replacement = await firstRefresh.Content
            .ReadFromJsonAsync<SessionTokens>();

        Assert.NotNull(replacement);

        // Ponowne użycie starego tokenu.
        using var replay = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new
            {
                refreshToken = original.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            replay.StatusCode);

        // Nowy token również musi być unieważniony.
        using var afterReplay = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new
            {
                refreshToken = replacement.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            afterReplay.StatusCode);

        // Access token także traci dostęp do API.
        using var me = await GetAuthorizedAsync(
            client,
            "/api/auth/me",
            replacement.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            me.StatusCode);
    }
    
    
    [Fact]
    public async Task ConcurrentRefreshes_ShouldRevokeSession()
    {
        using var factory = _environment.NewFactory();
        using var client = CreateClient(factory);

        var email = await CreateUserAsync(factory);

        var original = await LoginAsync(
            client, email, "Concurrent Refresh Test");

        // Dwa żądania z tym samym tokenem.
        var request1 = client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken = original.RefreshToken });

        var request2 = client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken = original.RefreshToken });

        var responses = await Task.WhenAll(
            request1, request2);

        using var response1 = responses[0];
        using var response2 = responses[1];

        var statuses = new[]
        {
            response1.StatusCode,
            response2.StatusCode
        };

        // Jedno odświeżenie powinno się udać.
        Assert.Single(
            statuses.Where(x => x == HttpStatusCode.OK));

        // Drugie musi zostać odrzucone.
        Assert.Single(
            statuses.Where(x =>
                x == HttpStatusCode.Unauthorized));

        var successfulResponse =
            response1.StatusCode == HttpStatusCode.OK
                ? response1
                : response2;

        var replacement = await successfulResponse.Content
            .ReadFromJsonAsync<SessionTokens>();

        Assert.NotNull(replacement);

        // Po wykryciu replay cała sesja
        // powinna być unieważniona.
        using var me = await GetAuthorizedAsync(
            client,
            "/api/auth/me",
            replacement.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            me.StatusCode);

        using var refresh = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new
            {
                refreshToken = replacement.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            refresh.StatusCode);
    }
    
    
[Fact]
public async Task ConcurrentRefreshAndLogout_ShouldEndSession()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    var original = await LoginAsync(
        client, email, "Concurrent Logout Test");

    // Sprawdzamy, czy sesja początkowo działa.
    using (var me = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        original.AccessToken))
    {
        Assert.Equal(
            HttpStatusCode.OK,
            me.StatusCode);
    }

    // Wysyłamy REFRESH i LOGOUT równocześnie.
    var refreshTask = client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = original.RefreshToken
        });

    var logoutTask = client.PostAsJsonAsync(
        "/api/auth/logout",
        new
        {
            refreshToken = original.RefreshToken
        });

    await Task.WhenAll(refreshTask, logoutTask);

    using var refresh = await refreshTask;
    using var logout = await logoutTask;

    // Wylogowanie musi się powieść.
    Assert.Equal(
        HttpStatusCode.NoContent,
        logout.StatusCode);

    // Refresh może wygrać wyścig
    // albo zostać odrzucony po logout.
    Assert.True(
        refresh.StatusCode == HttpStatusCode.OK ||
        refresh.StatusCode == HttpStatusCode.Unauthorized,
        $"Unexpected refresh status: {refresh.StatusCode}");

    // Oryginalny access token musi być odrzucony.
    using var originalMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        original.AccessToken);

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        originalMe.StatusCode);

    // Oryginalny refresh token nie może działać.
    using var originalRefresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = original.RefreshToken
        });

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        originalRefresh.StatusCode);

    // Jeśli REFRESH zdążył wystawić nowe tokeny,
    // muszą być już unieważnione przez LOGOUT.
    if (refresh.StatusCode == HttpStatusCode.OK)
    {
        var replacement = await refresh.Content
            .ReadFromJsonAsync<SessionTokens>();

        Assert.NotNull(replacement);

        using var newMe = await GetAuthorizedAsync(
            client,
            "/api/auth/me",
            replacement.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            newMe.StatusCode);

        using var newRefresh =
            await client.PostAsJsonAsync(
                "/api/auth/refresh",
                new
                {
                    refreshToken = replacement.RefreshToken
                });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            newRefresh.StatusCode);
    }
}

[Fact]
public async Task UserCannotAccessOrRevokeAnotherUsersSession()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    // Tworzymy dwa niezależne konta.
    var emailA = await CreateUserAsync(factory);
    var emailB = await CreateUserAsync(factory);

    var userA = await LoginAsync(
        client, emailA, "iPhone User A");

    var userB = await LoginAsync(
        client, emailB, "iPhone User B");

    // Użytkownik A pobiera swoje sesje.
    using var sessionsAResponse =
        await GetAuthorizedAsync(
            client,
            "/api/auth/sessions",
            userA.AccessToken);

    Assert.Equal(
        HttpStatusCode.OK,
        sessionsAResponse.StatusCode);

    var sessionsA = await sessionsAResponse.Content
        .ReadFromJsonAsync<List<SessionResponse>>();

    Assert.NotNull(sessionsA);

    var sessionA = Assert.Single(sessionsA);

    Assert.True(sessionA.IsCurrentSession);

    // Użytkownik B pobiera swoje sesje.
    using var sessionsBResponse =
        await GetAuthorizedAsync(
            client,
            "/api/auth/sessions",
            userB.AccessToken);

    Assert.Equal(
        HttpStatusCode.OK,
        sessionsBResponse.StatusCode);

    var sessionsB = await sessionsBResponse.Content
        .ReadFromJsonAsync<List<SessionResponse>>();

    Assert.NotNull(sessionsB);

    var sessionB = Assert.Single(sessionsB);

    Assert.True(sessionB.IsCurrentSession);

    // Identyfikatory muszą być różne.
    Assert.NotEqual(
        sessionA.SessionId,
        sessionB.SessionId);

    // Użytkownik A próbuje wylogować
    // urządzenie należące do użytkownika B.
    using var request = new HttpRequestMessage(
        HttpMethod.Delete,
        $"/api/auth/sessions/{sessionB.SessionId}");

    request.Headers.Authorization =
        new AuthenticationHeaderValue(
            "Bearer",
            userA.AccessToken);

    using var revokeResponse =
        await client.SendAsync(request);

    // Endpoint celowo zwraca neutralne 204,
    // nawet gdy sesja nie należy do użytkownika.
    Assert.Equal(
        HttpStatusCode.NoContent,
        revokeResponse.StatusCode);

    // Sesja użytkownika B musi nadal działać.
    using var userBMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        userB.AccessToken);

    Assert.Equal(
        HttpStatusCode.OK,
        userBMe.StatusCode);

    // Użytkownik B nadal może odświeżyć token.
    using var userBRefresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = userB.RefreshToken
        });

    Assert.Equal(
        HttpStatusCode.OK,
        userBRefresh.StatusCode);

    // Użytkownik A również pozostaje zalogowany.
    using var userAMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        userA.AccessToken);

    Assert.Equal(
        HttpStatusCode.OK,
        userAMe.StatusCode);
}

[Fact]
public async Task ExpiredSession_ShouldRejectAccessAndRefresh()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    var tokens = await LoginAsync(
        client, email, "Expired Session Test");

    // Początkowo użytkownik jest zalogowany.
    using (var me = await GetAuthorizedAsync(
               client, "/api/auth/me", tokens.AccessToken))
    {
        Assert.Equal(
            HttpStatusCode.OK,
            me.StatusCode);
    }

    // Symulujemy wygaśnięcie sesji w MariaDB.
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);

        var expiredAt = DateTime.UtcNow.AddMinutes(-1);

        var affected = await db.UserSessions
            .Where(x =>
                x.UserId == user.Id &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.ExpiresAtUtc,
                    expiredAt));

        Assert.Equal(1, affected);
    }

    // Access token musi zostać odrzucony.
    using var expiredMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        tokens.AccessToken);

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        expiredMe.StatusCode);

    // Refresh również nie może przedłużyć sesji.
    using var refresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new { refreshToken = tokens.RefreshToken });

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        refresh.StatusCode);
}

[Fact]
public async Task ExpiredRefreshToken_ShouldRejectRenewal()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    var tokens = await LoginAsync(
        client, email, "Expired Refresh Test");

    // Symulujemy wygaśnięcie refresh tokenu.
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);

        var expiredAt = DateTime.UtcNow.AddMinutes(-1);

        var affected = await db.RefreshTokens
            .Where(x =>
                x.UserId == user.Id &&
                x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.ExpiresAtUtc,
                    expiredAt));

        Assert.Equal(1, affected);
    }

    // Sam access token nadal jest ważny.
    using var me = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        tokens.AccessToken);

    Assert.Equal(
        HttpStatusCode.OK,
        me.StatusCode);

    // Ale wygasły refresh token musi być odrzucony.
    using var refresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new { refreshToken = tokens.RefreshToken });

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        refresh.StatusCode);
}


[Fact]
public async Task RefreshInsertFailure_ShouldRollbackRotation()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    var original = await LoginAsync(
        client, email, "Transaction Rollback Test");

    Guid userId;
    Guid sessionId;

    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await manager.FindByEmailAsync(email);
        Assert.NotNull(user);

        userId = user.Id;

        sessionId = await db.UserSessions
            .Where(x => x.UserId == userId)
            .Select(x => x.Id)
            .SingleAsync();

        // Symulujemy awarię INSERT w MariaDB.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER trg_RefreshTokens_TestFailure
            BEFORE INSERT ON RefreshTokens
            FOR EACH ROW
            SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Simulated insert failure'
            """);
    }

    var refreshFailed = false;

    try
    {
        try
        {
            using var response = await client.PostAsJsonAsync(
                "/api/auth/refresh",
                new
                {
                    refreshToken = original.RefreshToken
                });

            refreshFailed =
                (int)response.StatusCode >= 500;
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is MySqlException ||
            ex.GetBaseException() is MySqlException)
        {
            // TestServer może przekazać wyjątek
            // bazy bezpośrednio.
            refreshFailed = true;
        }
    }
    finally
    {
        // Usuwamy trigger nawet po niepowodzeniu.
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        await db.Database.ExecuteSqlRawAsync("""
            DROP TRIGGER IF EXISTS
            trg_RefreshTokens_TestFailure
            """);
    }

    Assert.True(
        refreshFailed,
        "Refresh should fail during simulated INSERT error.");

    // Sprawdzamy stan bazy po rollbacku.
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == sessionId);

        Assert.Null(session.RevokedAtUtc);

        var tokens = await db.RefreshTokens
            .AsNoTracking()
            .Where(x =>
                x.UserId == userId &&
                x.TokenFamilyId == sessionId)
            .ToListAsync();

        // Nie powstał żaden nowy token.
        var originalRecord = Assert.Single(tokens);

        // Pierwotny token nie został unieważniony.
        Assert.Null(originalRecord.RevokedAtUtc);
        Assert.Null(originalRecord.ReplacedByTokenId);
    }

    // Po usunięciu awarii można ponowić refresh.
    using var retry = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = original.RefreshToken
        });

    Assert.Equal(
        HttpStatusCode.OK,
        retry.StatusCode);
}


[Fact]
public async Task LockedSession_RefreshAndLogout_ShouldEndRevoked()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    var original = await LoginAsync(
        client, email, "Locked Session Test");

    using var scope = factory.Services.CreateScope();

    var db = scope.ServiceProvider
        .GetRequiredService<AppDbContext>();

    var manager = scope.ServiceProvider
        .GetRequiredService<UserManager<ApplicationUser>>();

    var user = await manager.FindByEmailAsync(email);
    Assert.NotNull(user);

    var sessionId = await db.UserSessions
        .Where(x =>
            x.UserId == user.Id &&
            x.RevokedAtUtc == null)
        .Select(x => x.Id)
        .SingleAsync();

    Task<HttpResponseMessage> refreshTask;
    Task<HttpResponseMessage> logoutTask;

    bool refreshWasPending;
    bool logoutWasPending;

    // Kontrolowana transakcja blokująca sesję.
    await using (var transaction =
        await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted))
    {
        try
        {
            // UPDATE pozyskuje blokadę rekordu InnoDB.
            // Zachowujemy wartości bez zmian.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE UserSessions
                SET LastActivityAtUtc = LastActivityAtUtc
                WHERE Id = {sessionId}
                """);

            // Uruchamiamy dwa konkurujące żądania.
            refreshTask = client.PostAsJsonAsync(
                "/api/auth/refresh",
                new
                {
                    refreshToken = original.RefreshToken
                });

            logoutTask = client.PostAsJsonAsync(
                "/api/auth/logout",
                new
                {
                    refreshToken = original.RefreshToken
                });

            // Dajemy żądaniom możliwość dotarcia
            // do zablokowanego rekordu.
            await Task.Delay(250);

            refreshWasPending = !refreshTask.IsCompleted;
            logoutWasPending = !logoutTask.IsCompleted;
        }
        finally
        {
            // Zwalniamy blokadę niezależnie
            // od przebiegu testu.
            await transaction.CommitAsync();
        }
    }

    using var refresh = await refreshTask;
    using var logout = await logoutTask;

    Assert.True(
        refreshWasPending && logoutWasPending,
        "Expected both requests to remain pending " +
        "while the session row was locked.");

    // Logout powinien się udać.
    Assert.Equal(
        HttpStatusCode.NoContent,
        logout.StatusCode);

    // Refresh może zakończyć się przed logoutem
    // albo zostać przez niego odrzucony.
    Assert.True(
        refresh.StatusCode == HttpStatusCode.OK ||
        refresh.StatusCode == HttpStatusCode.Unauthorized,
        $"Unexpected refresh status: {refresh.StatusCode}");

    // Sprawdzamy końcowy stan sesji w bazie.
    var session = await db.UserSessions
        .AsNoTracking()
        .SingleAsync(x => x.Id == sessionId);

    Assert.NotNull(session.RevokedAtUtc);

    // Żaden refresh token tej sesji
    // nie może pozostać aktywny.
    var activeTokens = await db.RefreshTokens
        .AsNoTracking()
        .CountAsync(x =>
            x.TokenFamilyId == sessionId &&
            x.RevokedAtUtc == null);

    Assert.Equal(0, activeTokens);

    // Oryginalny access token nie działa.
    using var originalMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        original.AccessToken);

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        originalMe.StatusCode);

    // Oryginalnego refresh tokenu
    // nie można ponownie wykorzystać.
    using var originalRefresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = original.RefreshToken
        });

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        originalRefresh.StatusCode);

    // Jeśli refresh wygrał, sprawdzamy również
    // wystawione przez niego tokeny.
    if (refresh.StatusCode == HttpStatusCode.OK)
    {
        var replacement = await refresh.Content
            .ReadFromJsonAsync<SessionTokens>();

        Assert.NotNull(replacement);

        using var replacementMe =
            await GetAuthorizedAsync(
                client,
                "/api/auth/me",
                replacement.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            replacementMe.StatusCode);

        using var replacementRefresh =
            await client.PostAsJsonAsync(
                "/api/auth/refresh",
                new
                {
                    refreshToken =
                        replacement.RefreshToken
                });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            replacementRefresh.StatusCode);
    }
}

[Fact]
public async Task UnconfirmedEmail_ShouldNotCreateSession()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    Guid userId;

    using (var scope = factory.Services.CreateScope())
    {
        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await manager.FindByEmailAsync(email);
        Assert.NotNull(user);

        userId = user.Id;
        user.EmailConfirmed = false;

        var result = await manager.UpdateAsync(user);
        Assert.True(result.Succeeded);
    }

    // Próba logowania poprawnym hasłem.
    using var login = await client.PostAsJsonAsync(
        "/api/auth/login",
        new
        {
            email,
            password = Password,
            deviceName = "Unconfirmed Test",
            platform = "iOS"
        });

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        login.StatusCode);

    // Nie może powstać żadna sesja.
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var sessionCount = await db.UserSessions
            .CountAsync(x => x.UserId == userId);

        Assert.Equal(0, sessionCount);
    }
}


[Fact]
public async Task InvalidTokens_ShouldNotAffectValidSession()
{
    using var factory = _environment.NewFactory();
    using var client = CreateClient(factory);

    var email = await CreateUserAsync(factory);

    var tokens = await LoginAsync(
        client, email, "Invalid Token Test");

    // Modyfikujemy jeden znak access tokenu.
    var position = tokens.AccessToken.Length / 2;

    var corruptedAccess =
        tokens.AccessToken[..position] +
        (tokens.AccessToken[position] == 'A' ? "B" : "A") +
        tokens.AccessToken[(position + 1)..];

    // Zmieniony token musi zostać odrzucony.
    using var invalidMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        corruptedAccess);

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        invalidMe.StatusCode);

    // Brak tokenu również musi zostać odrzucony.
    using var missingToken = await client.GetAsync(
        "/api/auth/me");

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        missingToken.StatusCode);

    // Nieprawidłowy refresh token.
    using var invalidRefresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = "invalid-refresh-token"
        });

    Assert.Equal(
        HttpStatusCode.Unauthorized,
        invalidRefresh.StatusCode);

    // Prawidłowa sesja nadal działa.
    using var validMe = await GetAuthorizedAsync(
        client,
        "/api/auth/me",
        tokens.AccessToken);

    Assert.Equal(
        HttpStatusCode.OK,
        validMe.StatusCode);

    // Prawidłowy refresh token nadal działa.
    using var validRefresh = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new
        {
            refreshToken = tokens.RefreshToken
        });

    Assert.Equal(
        HttpStatusCode.OK,
        validRefresh.StatusCode);
}


}
