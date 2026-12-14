using HnSqlite.Core.Ingestion;
using HnSqlite.Tests.Infrastructure;

namespace HnSqlite.Tests.Ingestion;

public sealed class ItemIngestorTests
{
    [Fact]
    public async Task FirstRun_BackfillsTheConfiguredWindow()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.InitialBackfillCount = 10);
        harness.Server.SetStories(1, 20);
        harness.Server.MaxItemId = 20;

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(20, result.MaxItemId);
        Assert.Equal(20, result.HighWaterMark);
        Assert.Equal(10, result.NewItemsStored);
        Assert.Equal(0, result.NewItemsFailed);
        Assert.Equal(10, await harness.Store.CountItemsAsync(cancellationToken));
        Assert.Null(await harness.Store.GetItemAsync(10, cancellationToken));
        Assert.NotNull(await harness.Store.GetItemAsync(11, cancellationToken));
        Assert.NotNull(await harness.Store.GetItemAsync(20, cancellationToken));
        Assert.Equal(0, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(10)));
    }

    [Fact]
    public async Task SubsequentRun_FetchesOnlyNewItems()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(1, 25);
        harness.Server.MaxItemId = 20;
        await harness.Ingestor.RunOnceAsync(cancellationToken);

        harness.Server.MaxItemId = 25;
        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(5, result.NewItemsStored);
        Assert.Equal(25, result.HighWaterMark);
        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(15)));
        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(25)));
        Assert.Equal(15, await harness.Store.CountItemsAsync(cancellationToken));
    }

    [Fact]
    public async Task RunWithoutNewItems_ReportsNoActivity()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(1, 20);
        harness.Server.MaxItemId = 20;
        await harness.Ingestor.RunOnceAsync(cancellationToken);

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.False(result.HasActivity);
        Assert.Equal(20, result.HighWaterMark);
    }

    [Fact]
    public async Task ItemsAreFetchedInBatchesAcrossBoundaries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(
            cancellationToken,
            options =>
            {
                options.BatchSize = 3;
                options.InitialBackfillCount = 10;
            });
        harness.Server.SetStories(1, 10);
        harness.Server.MaxItemId = 10;

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(10, result.NewItemsStored);
        Assert.Equal(10, await harness.Store.CountItemsAsync(cancellationToken));
        Assert.Equal(10, await harness.Store.GetHighWaterMarkAsync(cancellationToken));
    }

    [Fact]
    public async Task UnavailableItem_IsRecordedAndRecoveredOnALaterRun()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(11, 20);
        harness.Server.RemoveItem(18);
        harness.Server.MaxItemId = 20;

        var first = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(9, first.NewItemsStored);
        Assert.Equal(1, first.NewItemsFailed);
        Assert.Equal(20, first.HighWaterMark);
        var failure = Assert.Single(await harness.Store.GetFailedItemsAsync(cancellationToken));
        Assert.Equal(18, failure.Id);
        Assert.Equal(ItemIngestor.ItemUnavailableReason, failure.LastError);

        harness.Server.SetItem(18, SampleItems.Story(18));
        var second = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(1, second.RetriedItemsRecovered);
        Assert.Equal(0, second.RetriedItemsFailed);
        Assert.Empty(await harness.Store.GetFailedItemsAsync(cancellationToken));
        Assert.NotNull(await harness.Store.GetItemAsync(18, cancellationToken));
    }

    [Fact]
    public async Task FailedItem_IsAbandonedAfterMaxItemAttempts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.MaxItemAttempts = 3);
        harness.Server.SetStories(11, 20);
        harness.Server.RemoveItem(15);
        harness.Server.MaxItemId = 20;

        for (var run = 0; run < 6; run++)
        {
            await harness.Ingestor.RunOnceAsync(cancellationToken);
        }

        var failure = Assert.Single(await harness.Store.GetFailedItemsAsync(cancellationToken));
        Assert.Equal(3, failure.Attempts);
        Assert.Equal(3, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(15)));
    }

    [Fact]
    public async Task ItemThatFailsWithAnHttpError_IsRecordedAsFailed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(11, 20);
        harness.Server.SetStatus(HackerNewsTestServer.ItemPath(12), System.Net.HttpStatusCode.Forbidden);
        harness.Server.MaxItemId = 20;

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(1, result.NewItemsFailed);
        var failure = Assert.Single(await harness.Store.GetFailedItemsAsync(cancellationToken));
        Assert.Equal(12, failure.Id);
        Assert.Contains("403", failure.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransientItemErrors_AreAbsorbedByClientRetries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(11, 20);
        harness.Server.FailTransiently(HackerNewsTestServer.ItemPath(13), 1);
        harness.Server.MaxItemId = 20;

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(10, result.NewItemsStored);
        Assert.Equal(0, result.NewItemsFailed);
        Assert.Empty(await harness.Store.GetFailedItemsAsync(cancellationToken));
    }

    [Fact]
    public async Task DeletedAndDeadItems_AreStoredWithFlags()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.InitialBackfillCount = 3);
        harness.Server.SetItem(1, SampleItems.Story(1));
        harness.Server.SetItem(2, SampleItems.Deleted(2));
        harness.Server.SetItem(3, SampleItems.Dead(3));
        harness.Server.MaxItemId = 3;

        await harness.Ingestor.RunOnceAsync(cancellationToken);

        var deleted = await harness.Store.GetItemAsync(2, cancellationToken);
        var dead = await harness.Store.GetItemAsync(3, cancellationToken);
        Assert.NotNull(deleted);
        Assert.True(deleted.Deleted);
        Assert.NotNull(dead);
        Assert.True(dead.Dead);
    }

    [Fact]
    public async Task EveryItemType_IsStored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.InitialBackfillCount = 4);
        harness.Server.SetItem(1, SampleItems.Poll(1, 2, 3));
        harness.Server.SetItem(2, SampleItems.PollOption(2, 1));
        harness.Server.SetItem(3, SampleItems.PollOption(3, 1));
        harness.Server.SetItem(4, SampleItems.Comment(4, 1));
        harness.Server.MaxItemId = 4;

        await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal("poll", (await harness.Store.GetItemAsync(1, cancellationToken))?.Type);
        Assert.Equal(1, (await harness.Store.GetItemAsync(2, cancellationToken))?.Poll);
        Assert.Equal(1, (await harness.Store.GetItemAsync(4, cancellationToken))?.Parent);
    }

    [Fact]
    public async Task ZeroBackfill_PersistsTheStartingPoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.InitialBackfillCount = 0);
        harness.Server.SetStories(1, 12);
        harness.Server.MaxItemId = 10;

        var first = await harness.Ingestor.RunOnceAsync(cancellationToken);
        harness.Server.MaxItemId = 12;
        var second = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(0, first.NewItemsStored);
        Assert.Equal(10, first.HighWaterMark);
        Assert.Equal(2, second.NewItemsStored);
        Assert.Equal(12, second.HighWaterMark);
    }

    [Fact]
    public async Task BackfillLargerThanHistory_StartsAtTheFirstItem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.InitialBackfillCount = 1000);
        harness.Server.SetStories(1, 5);
        harness.Server.MaxItemId = 5;

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(5, result.NewItemsStored);
    }

    [Fact]
    public async Task LegacyDatabase_ResumesAfterItsHighestItem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);
        await LegacyDatabase.CreateAsync(harness.Store.DatabasePath, [13, 14, 15], cancellationToken);
        await harness.Store.InitializeAsync(cancellationToken);
        harness.Server.SetStories(1, 18);
        harness.Server.MaxItemId = 18;

        var result = await harness.Ingestor.RunOnceAsync(cancellationToken);

        Assert.Equal(3, result.NewItemsStored);
        Assert.Equal(6, await harness.Store.CountItemsAsync(cancellationToken));
        Assert.Equal(0, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(15)));
        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(16)));
    }

    [Fact]
    public async Task MaxItemFailure_PropagatesAndLeavesStateUntouched()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStatus(HackerNewsTestServer.MaxItemPath, System.Net.HttpStatusCode.BadRequest);

        await Assert.ThrowsAsync<HttpRequestException>(() => harness.Ingestor.RunOnceAsync(cancellationToken));

        Assert.Null(await harness.Store.GetHighWaterMarkAsync(cancellationToken));
    }

    [Fact]
    public async Task Cancellation_IsHonoured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken);
        harness.Server.SetStories(1, 20);
        harness.Server.MaxItemId = 20;
        harness.Server.ResponseDelay = TimeSpan.FromSeconds(30);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Ingestor.RunOnceAsync(cancellation.Token));
    }

    [Theory]
    [InlineData(1L, 1L, 1)]
    [InlineData(5L, 9L, 5)]
    [InlineData(9L, 5L, 0)]
    public void CreateRange_ProducesInclusiveRange(long first, long last, int expectedLength)
    {
        var range = ItemIngestor.CreateRange(first, last);

        Assert.Equal(expectedLength, range.Length);
        if (expectedLength > 0)
        {
            Assert.Equal(first, range[0]);
            Assert.Equal(last, range[^1]);
        }
    }
}
