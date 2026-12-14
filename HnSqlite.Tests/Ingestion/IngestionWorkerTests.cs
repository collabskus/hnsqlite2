using System.Net;
using HnSqlite.Core.Storage;
using HnSqlite.Tests.Infrastructure;

namespace HnSqlite.Tests.Ingestion;

public sealed class IngestionWorkerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Worker_InitializesDatabaseAndIngestsItems()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);
        harness.Server.SetStories(1, 20);
        harness.Server.MaxItemId = 20;
        using var worker = harness.CreateWorker();

        await worker.StartAsync(cancellationToken);
        var ingested = await Eventually.SucceedsAsync(
            async () => File.Exists(harness.Store.DatabasePath) && await harness.Store.GetHighWaterMarkAsync(cancellationToken) == 20,
            Timeout,
            cancellationToken);
        await worker.StopAsync(cancellationToken);

        Assert.True(ingested);
        Assert.Equal(SchemaMigrations.LatestVersion, await harness.Store.GetSchemaVersionAsync(cancellationToken));
        Assert.Equal(10, await harness.Store.CountItemsAsync(cancellationToken));
    }

    [Fact]
    public async Task Worker_PicksUpNewItemsOnLaterTicks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(1, 30);
        harness.Server.MaxItemId = 20;
        using var worker = harness.CreateWorker();

        await worker.StartAsync(cancellationToken);
        await Eventually.SucceedsAsync(async () => await harness.Store.GetHighWaterMarkAsync(cancellationToken) == 20, Timeout, cancellationToken);
        harness.Server.MaxItemId = 30;
        var caughtUp = await Eventually.SucceedsAsync(async () => await harness.Store.GetHighWaterMarkAsync(cancellationToken) == 30, Timeout, cancellationToken);
        await worker.StopAsync(cancellationToken);

        Assert.True(caughtUp);
        Assert.Equal(20, await harness.Store.CountItemsAsync(cancellationToken));
    }

    [Fact]
    public async Task Worker_SurvivesFailedCycles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(1, 20);
        harness.Server.MaxItemId = 20;
        harness.Server.SetStatus(HackerNewsTestServer.MaxItemPath, HttpStatusCode.BadRequest);
        using var worker = harness.CreateWorker();

        await worker.StartAsync(cancellationToken);
        await Eventually.SucceedsAsync(
            () => Task.FromResult(harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath) >= 3),
            Timeout,
            cancellationToken);
        harness.Server.ClearStatus(HackerNewsTestServer.MaxItemPath);
        var recovered = await Eventually.SucceedsAsync(async () => await harness.Store.GetHighWaterMarkAsync(cancellationToken) == 20, Timeout, cancellationToken);
        await worker.StopAsync(cancellationToken);

        Assert.True(recovered);
        Assert.NotNull(worker.ExecuteTask);
        Assert.True(worker.ExecuteTask.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Worker_StopsGracefullyWhileARequestIsInFlight()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.MaxItemId = 20;
        harness.Server.ResponseDelay = TimeSpan.FromSeconds(30);
        using var worker = harness.CreateWorker();

        await worker.StartAsync(cancellationToken);
        await Eventually.SucceedsAsync(
            () => Task.FromResult(harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath) >= 1),
            Timeout,
            cancellationToken);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await worker.StopAsync(cancellationToken);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.NotNull(worker.ExecuteTask);
        Assert.True(worker.ExecuteTask.IsCompleted);
        Assert.Null(await harness.Store.GetHighWaterMarkAsync(cancellationToken));
    }
}
