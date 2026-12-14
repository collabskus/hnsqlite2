using System.Collections.Concurrent;
using HnSqlite.Core.Configuration;
using HnSqlite.Core.Diagnostics;
using HnSqlite.Core.HackerNews;
using HnSqlite.Core.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Ingestion;

public sealed class ItemIngestor(
    HackerNewsClient client,
    ItemStore store,
    IOptions<HnSqliteOptions> options,
    TimeProvider timeProvider,
    ILogger<ItemIngestor> logger)
{
    public const string ItemUnavailableReason = "The API returned no item for this id.";

    public async Task<IngestionResult> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var startedAt = timeProvider.GetTimestamp();

        var maxItemId = await client.GetMaxItemIdAsync(cancellationToken).ConfigureAwait(false);
        var highWaterMark = await store.GetHighWaterMarkAsync(cancellationToken).ConfigureAwait(false)
            ?? await EstablishStartingPointAsync(maxItemId, settings, cancellationToken).ConfigureAwait(false);

        var retryIds = await store.GetRetryableFailedItemIdsAsync(settings.MaxItemAttempts, settings.BatchSize, cancellationToken).ConfigureAwait(false);
        var retried = retryIds.Count > 0
            ? await ProcessBatchAsync(retryIds, null, settings, cancellationToken).ConfigureAwait(false)
            : default;

        var stored = 0;
        var failed = 0;

        if (maxItemId > highWaterMark)
        {
            var pending = maxItemId - highWaterMark;
            if (pending > settings.BatchSize)
            {
                logger.CatchingUp(highWaterMark + 1, maxItemId, pending);
            }

            for (var first = highWaterMark + 1; first <= maxItemId; first += settings.BatchSize)
            {
                var last = Math.Min(first + settings.BatchSize - 1, maxItemId);
                var outcome = await ProcessBatchAsync(CreateRange(first, last), last, settings, cancellationToken).ConfigureAwait(false);
                stored += outcome.Stored;
                failed += outcome.Failed;
                highWaterMark = last;
            }
        }

        var result = new IngestionResult(
            maxItemId,
            highWaterMark,
            stored,
            failed,
            retried.Stored,
            retried.Failed,
            timeProvider.GetElapsedTime(startedAt));

        if (result.HasActivity)
        {
            logger.IngestionCompleted(
                result.NewItemsStored,
                result.NewItemsFailed,
                result.RetriedItemsRecovered,
                result.RetriedItemsFailed,
                result.HighWaterMark,
                result.MaxItemId,
                result.Elapsed);
        }
        else
        {
            logger.NoNewItems(maxItemId);
        }

        return result;
    }

    public static long[] CreateRange(long first, long last)
    {
        if (last < first)
        {
            return [];
        }

        var ids = new long[checked((int)(last - first + 1))];
        for (var index = 0; index < ids.Length; index++)
        {
            ids[index] = first + index;
        }

        return ids;
    }

    private async Task<long> EstablishStartingPointAsync(long maxItemId, HnSqliteOptions settings, CancellationToken cancellationToken)
    {
        var startingPoint = Math.Max(0, maxItemId - settings.InitialBackfillCount);
        await store.SetHighWaterMarkAsync(startingPoint, cancellationToken).ConfigureAwait(false);
        logger.StartingPointEstablished(startingPoint);
        return startingPoint;
    }

    private async Task<BatchOutcome> ProcessBatchAsync(
        IReadOnlyList<long> ids,
        long? highWaterMark,
        HnSqliteOptions settings,
        CancellationToken cancellationToken)
    {
        var items = new ConcurrentBag<HackerNewsItem>();
        var failures = new ConcurrentBag<ItemFailure>();
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = settings.MaxConcurrency,
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(ids, parallelOptions, async (id, token) =>
        {
            try
            {
                var item = await client.GetItemAsync(id, token).ConfigureAwait(false);
                if (item is null)
                {
                    failures.Add(new ItemFailure(id, ItemUnavailableReason));
                    logger.ItemFetchFailed(id, ItemUnavailableReason);
                    return;
                }

                items.Add(item.Id == id ? item : item with { Id = id });
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
            {
                failures.Add(new ItemFailure(id, exception.Message));
                logger.ItemFetchFailed(id, exception.Message);
            }
        }).ConfigureAwait(false);

        var orderedItems = items.OrderBy(static item => item.Id).ToArray();
        var orderedFailures = failures.OrderBy(static failure => failure.Id).ToArray();

        await store.SaveBatchAsync(orderedItems, orderedFailures, highWaterMark, cancellationToken).ConfigureAwait(false);
        logger.BatchStored(highWaterMark, orderedItems.Length, orderedFailures.Length);

        return new BatchOutcome(orderedItems.Length, orderedFailures.Length);
    }
}
