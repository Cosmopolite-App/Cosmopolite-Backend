using Cosmopolite.Api.Data;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Email;
using Cosmopolite.Api.Services.Auth;
using Cosmopolite.Api.Services.Travel;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Localization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.DataProtection;

using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Net;

using Cosmopolite.Api.Infrastructure.HealthChecks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

var useReverseProxy = builder.Configuration
    .GetValue<bool>("ReverseProxy:Enabled");

if (useReverseProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(
        options =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedProto;

            options.ForwardLimit = 1;

            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();

            options.KnownProxies.Add(IPAddress.Loopback);
            options.KnownProxies.Add(IPAddress.IPv6Loopback);

            options.ForwardedForHeaderName =
                "CF-Connecting-IP";
        });
}

var dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("Cosmopolite.Api");

var keysDirectory = builder.Configuration[
    "DataProtection:KeysDirectory"];

if (!string.IsNullOrWhiteSpace(keysDirectory))
{
    if (!Path.IsPathFullyQualified(keysDirectory))
    {
        throw new InvalidOperationException(
            "Data Protection keys directory must be an absolute path.");
    }

    Directory.CreateDirectory(keysDirectory);

    dataProtection.PersistKeysToFileSystem(
        new DirectoryInfo(keysDirectory));
}
else if (builder.Environment.IsProduction())
{
    throw new InvalidOperationException(
        "DataProtection:KeysDirectory must be configured in production.");
}

builder.Services.AddControllers();
builder.Services.AddHealthChecks()
    .AddCheck(
        "api",
        () => HealthCheckResult.Healthy(),
        tags: new[] { "live", "ready" })
    .AddCheck<MariaDbHealthCheck>(
        "mariadb",
        tags: new[] { "ready" },
        timeout: TimeSpan.FromSeconds(5));

builder.Services.AddLocalization(options =>
{
    options.ResourcesPath = "Resources";
});

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    var supportedLanguages = new[]
    {
        "en",
        "pl",
        "es",
        "pt-BR",
        "zh-Hans"
    };

    options.SetDefaultCulture("en");

    options.AddSupportedCultures(supportedLanguages);
    options.AddSupportedUICultures(supportedLanguages);

    options.RequestCultureProviders.Clear();
    
    options.RequestCultureProviders.Add(new AcceptLanguageHeaderRequestCultureProvider());
});
builder.Services.AddOpenApi();


var connectionString = builder.Configuration
    .GetConnectionString("MariaDb")
    ?? throw new InvalidOperationException("MariaDb connection string not found");
    
var mariaDbVersion = builder.Configuration[
    "Database:ServerVersion"];

builder.Services.AddDbContext<AppDbContext>(options =>
{
    var serverVersion =
        string.IsNullOrWhiteSpace(mariaDbVersion)
            ? ServerVersion.AutoDetect(connectionString)
            : new MariaDbServerVersion(
                Version.Parse(mariaDbVersion));

    options.UseMySql(
        connectionString,
        serverVersion);
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
{
    options.User.RequireUniqueEmail = true;

    options.Password.RequiredLength = 8;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = false;
    
    options.SignIn.RequireConfirmedEmail = true;
    
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    
    options.Tokens.EmailConfirmationTokenProvider = TokenOptions.DefaultEmailProvider;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme =
        IdentityConstants.BearerScheme;

    options.DefaultChallengeScheme =
        IdentityConstants.BearerScheme;

    options.DefaultForbidScheme =
        IdentityConstants.BearerScheme;
})
.AddBearerToken(IdentityConstants.BearerScheme, options =>
{
    options.BearerTokenExpiration =
        TimeSpan.FromMinutes(15);

    options.RefreshTokenExpiration =
        TimeSpan.FromDays(30);

    options.Events = new BearerTokenEvents
    {
        OnMessageReceived = async context =>
        {
            var authorization = context.Request
                .Headers.Authorization.ToString();

            if (!authorization.StartsWith(
                    "Bearer ",
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var rawToken =
                authorization["Bearer ".Length..];

            var ticket = context.Options
                .BearerTokenProtector
                .Unprotect(rawToken);
            
            if (ticket?.Properties.ExpiresUtc
                    is not { } expiresAtUtc ||
                expiresAtUtc <= DateTimeOffset.UtcNow)
            {
                return;
            }

            var principal = ticket.Principal;

            var services =
                context.HttpContext.RequestServices;

            var identityOptions = services
                .GetRequiredService<IOptions<IdentityOptions>>()
                .Value;

            var userIdValue = principal.FindFirst(
                identityOptions.ClaimsIdentity
                    .UserIdClaimType)?.Value;

            var securityStamp = principal.FindFirst(
                identityOptions.ClaimsIdentity
                    .SecurityStampClaimType)?.Value;

            var sessionIdValue = principal.FindFirst(
                "cosmopolite:session_id")?.Value;
            
            if (!Guid.TryParse(
                    userIdValue, out var userId) ||
                !Guid.TryParse(
                    sessionIdValue, out var sessionId) ||
                string.IsNullOrWhiteSpace(securityStamp))
            {
                context.Fail("Invalid session.");
                return;
            }

            var db = services
                .GetRequiredService<AppDbContext>();

            var now = DateTime.UtcNow;

            
            var lastActivityAtUtc = await db.UserSessions
                .AsNoTracking()
                .Where(session =>
                    session.Id == sessionId &&
                    session.UserId == userId &&
                    session.RevokedAtUtc == null &&
                    session.ExpiresAtUtc > now &&
                    session.User.DeletedAtUtc == null &&
                    session.User.EmailConfirmed &&
                    session.User.SecurityStamp == securityStamp)
                .Select(session =>
                    (DateTime?)session.LastActivityAtUtc)
                .SingleOrDefaultAsync(
                    context.HttpContext.RequestAborted);

            if (lastActivityAtUtc is null)
            {
                context.Fail("Session unavailable.");
                return;
            }
            
            var activityThreshold = now.AddMinutes(-5);

            if (lastActivityAtUtc.Value <= activityThreshold)
            {
                await db.UserSessions
                    .Where(session =>
                        session.Id == sessionId &&
                        session.UserId == userId &&
                        session.RevokedAtUtc == null &&
                        session.ExpiresAtUtc > now &&
                        session.LastActivityAtUtc <= activityThreshold)
                    .ExecuteUpdateAsync(setters => setters
                            .SetProperty(
                                session => session.LastActivityAtUtc,
                                now),
                        context.HttpContext.RequestAborted);
            }
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddHttpClient<IConfirmationEmailSender, ResendConfirmationEmailSender>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(8);
        client.MaxResponseContentBufferSize = 64 * 1024;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false
    })
    .RedactLoggedHeaders(new[] { "Authorization", "Idempotency-Key" });
builder.Services.AddSingleton<EmailVerificationTokenService>();
builder.Services.AddSingleton<RegistrationRecoveryTokenService>();
builder.Services.AddScoped<RegistrationRecoveryService>();
builder.Services.AddScoped<UnconfirmedAccountCleanupService>();
builder.Services.AddScoped<SessionTokenService>();
builder.Services.AddScoped<ITripService, TripService>();
builder.Services.AddScoped<IPlaceService, PlaceService>();
builder.Services.AddScoped<IVisitService, VisitService>();

if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHostedService<UnconfirmedAccountCleanupWorker>();
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("auth-login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    
    options.AddPolicy("auth-register", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    
    options.AddPolicy("auth-resend", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString()
            ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 3,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    
    options.AddPolicy("email-confirm", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("auth-resume", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("auth-recovery", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("auth-refresh", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

var app = builder.Build();

if (useReverseProxy)
{
    app.UseForwardedHeaders();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!useReverseProxy)
{
    app.UseHttpsRedirection();
}

app.UseRequestLocalization();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks(
        "/health/live",
        new HealthCheckOptions
        {
            Predicate = check =>
                check.Tags.Contains("live")
        })
    .AllowAnonymous();

app.MapHealthChecks(
        "/health/ready",
        new HealthCheckOptions
        {
            Predicate = check =>
                check.Tags.Contains("ready")
        })
    .AllowAnonymous();

app.MapControllers();

app.Run();