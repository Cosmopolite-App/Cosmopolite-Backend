using Cosmopolite.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Cosmopolite.Api.Infrastructure.HealthChecks;

public sealed class MariaDbHealthCheck(
    IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope =
                scopeFactory.CreateAsyncScope();

            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            if (!await db.Database.CanConnectAsync(
                    cancellationToken))
            {
                return HealthCheckResult.Unhealthy(
                    "Database unavailable.");
            }

            var pendingMigrations = await db.Database
                .GetPendingMigrationsAsync(
                    cancellationToken);

            if (pendingMigrations.Any())
            {
                return HealthCheckResult.Unhealthy(
                    "Database migrations are pending.");
            }

            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy(
                "Database health check failed.",
                exception);
        }
    }
}