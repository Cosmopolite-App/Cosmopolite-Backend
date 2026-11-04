using Cosmopolite.Api.Data;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MariaDb;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AuthSecurityEnvironment : IAsyncLifetime
{
    private readonly MariaDbContainer _mariaDb =
        new MariaDbBuilder("mariadb:11.4")
            .WithDatabase("cosmopolite_tests")
            .WithUsername("cosmo_test")
            .WithPassword("TestPassword123!")
            .Build();

    private readonly IContainer _mailpit =
        new ContainerBuilder("axllent/mailpit:v1.27.4")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(
                Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request =>
                        request.ForPort(8025)
                            .ForPath("/api/v1/messages")))
            .Build();

    
    public CosmopoliteTestFactory NewFactory(
        string? dataProtectionKeysDirectory = null)
    {
        return new CosmopoliteTestFactory(
            _mariaDb.GetConnectionString(),
            _mailpit.Hostname,
            _mailpit.GetMappedPublicPort(1025),
            dataProtectionKeysDirectory);
    }

    
    
    public CosmopoliteTestFactory NewFactoryWithBrokenSmtp()
    {
        return new CosmopoliteTestFactory(
            _mariaDb.GetConnectionString(),
            "127.0.0.1",
            1);
    }


    public async Task InitializeAsync()
    {
        await _mariaDb.StartAsync();
        await _mailpit.StartAsync();

        using var factory = NewFactory();
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        // Zabezpieczenie przed przypadkowym użyciem dev/prod.
        Assert.Equal(
            "cosmopolite_tests",
            db.Database.GetDbConnection().Database);

        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _mailpit.DisposeAsync();
        await _mariaDb.DisposeAsync();
    }
    
    
    public Task StopMariaDbAsync()
    {
        return _mariaDb.StopAsync();
    }

    public Task StartMariaDbAsync()
    {
        return _mariaDb.StartAsync();
    }

}