using HnSqlite.Core.Configuration;
using HnSqlite.Core.Diagnostics;
using HnSqlite.Core.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Ingestion;

public sealed class IngestionWorker(
    ItemStore store,
    ItemIngestor ingestor,
    IOptions<HnSqliteOptions> options,
    TimeProvider timeProvider,
    ILogger<IngestionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        await store.InitializeAsync(stoppingToken).ConfigureAwait(false);
        logger.WorkerStarted(settings.PollInterval);

        using var timer = new PeriodicTimer(settings.PollInterval, timeProvider);

        try
        {
            do
            {
                await RunCycleAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.WorkerStopped();
        }
    }

    private async Task RunCycleAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ingestor.RunOnceAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.IngestionCycleFailed(exception);
        }
    }
}
