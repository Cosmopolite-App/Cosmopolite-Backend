
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cosmopolite.Api.Services.Auth;

public sealed class UnconfirmedAccountCleanupWorker
    : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UnconfirmedAccountCleanupWorker> _logger;

    public UnconfirmedAccountCleanupWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<UnconfirmedAccountCleanupWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunCleanupAsync(stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunCleanupAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunCleanupAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope =
                _scopeFactory.CreateAsyncScope();

            var cleanup = scope.ServiceProvider
                .GetRequiredService<UnconfirmedAccountCleanupService>();

            var deleted = await cleanup.CleanupAsync(
                cancellationToken);

            _logger.LogInformation("Unconfirmed accounts cleanup: deleted {Count} accounts.", deleted);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unconfirmed accounts cleanup failed.");
        }
    }
}
