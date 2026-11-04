using Cosmopolite.Api.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class CosmopoliteTestFactory
    : WebApplicationFactory<AuthController>
{
    private readonly string _connectionString;
    private readonly string _smtpHost;
    private readonly int _smtpPort;
    private readonly string? _dataProtectionKeysDirectory;


    public CosmopoliteTestFactory(
        string connectionString,
        string smtpHost,
        int smtpPort,
        string? dataProtectionKeysDirectory = null)
    {
        _connectionString = connectionString;
        _smtpHost = smtpHost;
        _smtpPort = smtpPort;
        _dataProtectionKeysDirectory = dataProtectionKeysDirectory;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Konfiguracja bazy dostępna przed uruchomieniem Program.cs.
        builder.ConfigureHostConfiguration(config =>
        {
            config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:MariaDb"] = _connectionString,
                    ["DataProtection:KeysDirectory"] = _dataProtectionKeysDirectory
                });
        });

        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.UseContentRoot(Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "../../../../Cosmopolite.Api")));

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:MariaDb"] = _connectionString,
                    ["Smtp:Host"] = _smtpHost,
                    ["Smtp:Port"] = _smtpPort.ToString(),
                    ["Smtp:FromEmail"] = "test@cosmopolite.local",
                    ["Smtp:FromName"] = "Cosmopolite Tests",
                    ["RegistrationRecovery:Url"] = "https://example.com/recover-registration",
                    ["DataProtection:KeysDirectory"] = _dataProtectionKeysDirectory
                });
        });
    }
}