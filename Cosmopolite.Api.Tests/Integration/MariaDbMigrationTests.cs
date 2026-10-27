using Cosmopolite.Api.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MariaDb;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class MariaDbMigrationTests
{
    [Fact]
    public async Task Migrations_ShouldCreateRequiredTables()
    {
        // Arrange: osobna, tymczasowa MariaDB.
        await using var mariaDb = new MariaDbBuilder("mariadb:11.4")
            .WithDatabase("cosmopolite_tests")
            .WithUsername("cosmo_test")
            .WithPassword("TestPassword123!")
            .Build();

        await mariaDb.StartAsync();

        var connectionString = mariaDb.GetConnectionString();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(
                connectionString,
                ServerVersion.AutoDetect(connectionString))
            .Options;

        await using var dbContext = new AppDbContext(options);

        // Act: wykonaj wszystkie migracje.
        await dbContext.Database.MigrateAsync();

        // Assert: połączenie z bazą działa.
        Assert.True(
            await dbContext.Database.CanConnectAsync());

        // Istnieją tabele ASP.NET Identity.
        Assert.Empty(
            await dbContext.Users.ToListAsync());

        // Istnieje EmailVerificationSessions.
        Assert.Empty(
            await dbContext.EmailVerificationSessions.ToListAsync());

        // Wszystkie migracje zostały wykonane.
        var pendingMigrations =
            await dbContext.Database.GetPendingMigrationsAsync();

        Assert.Empty(pendingMigrations);
    }
}