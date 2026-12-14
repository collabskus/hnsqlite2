using HnSqlite.Core.Configuration;
using HnSqlite.Core.HackerNews;
using HnSqlite.Core.Storage;
using HnSqlite.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HnSqlite.Tests.Storage;

public sealed class ItemStoreTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task InitializeAsync_CreatesSchemaAtLatestVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = CreateStore();

        await store.InitializeAsync(cancellationToken);

        Assert.Equal(SchemaMigrations.LatestVersion, await store.GetSchemaVersionAsync(cancellationToken));
        foreach (var table in new[] { "Items", "IngestionState", "FailedItems" })
        {
            var count = await LegacyDatabase.ScalarAsync(
                store.DatabasePath,
                $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}';",
                cancellationToken);
            Assert.Equal(1L, count);
        }
    }

    [Fact]
    public async Task InitializeAsync_IsIdempotent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = CreateStore();

        await store.InitializeAsync(cancellationToken);
        await store.SaveBatchAsync([Item(1)], [], 1, cancellationToken);
        await store.InitializeAsync(cancellationToken);

        Assert.Equal(SchemaMigrations.LatestVersion, await store.GetSchemaVersionAsync(cancellationToken));
        Assert.Equal(1, await store.CountItemsAsync(cancellationToken));
    }

    [Fact]
    public async Task InitializeAsync_EnablesWriteAheadLogging()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = CreateStore();

        await store.InitializeAsync(cancellationToken);

        var mode = await LegacyDatabase.ScalarAsync(store.DatabasePath, "PRAGMA journal_mode;", cancellationToken);
        Assert.Equal("wal", Assert.IsType<string>(mode), ignoreCase: true);
    }

    [Fact]
    public async Task InitializeAsync_CreatesMissingDirectories()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = CreateStore(Path.Combine("nested", "deeper", "items.sqlite"));

        await store.InitializeAsync(cancellationToken);

        Assert.True(File.Exists(store.DatabasePath));
    }

    [Fact]
    public void Constructor_ResolvesRelativePathsToFullPaths()
    {
        var store = new ItemStore(
            Options.Create(TestSettings.Create("relative.sqlite")),
            TimeProvider.System,
            NullLogger<ItemStore>.Instance);

        Assert.True(Path.IsPathFullyQualified(store.DatabasePath));
        Assert.Equal(Path.GetFullPath("relative.sqlite"), store.DatabasePath);
    }

    [Fact]
    public async Task InitializeAsync_UpgradesLegacyDatabaseWithoutLosingData()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = _directory.Combine("legacy.sqlite");
        await LegacyDatabase.CreateAsync(path, [100, 101, 105], cancellationToken);
        var store = CreateStore("legacy.sqlite");

        await store.InitializeAsync(cancellationToken);

        Assert.Equal(SchemaMigrations.LatestVersion, await store.GetSchemaVersionAsync(cancellationToken));
        Assert.Equal(3, await store.CountItemsAsync(cancellationToken));
        Assert.Equal(105, await store.GetHighWaterMarkAsync(cancellationToken));

        var item = await store.GetItemAsync(101, cancellationToken);
        Assert.NotNull(item);
        Assert.Equal("story", item.Type);
        Assert.Equal("legacy101", item.By);
        Assert.Equal("Legacy 101", item.Title);
        Assert.False(item.Deleted);
        Assert.False(item.Dead);
    }

    [Fact]
    public async Task SaveBatchAsync_RoundTripsEveryStoredField()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);
        var original = new HackerNewsItem
        {
            Id = 77,
            Type = "pollopt",
            By = "someone",
            Time = 1_234_567,
            Text = "<p>Body</p>",
            Parent = 70,
            Poll = 71,
            Url = "https://example.com",
            Score = 42,
            Title = "Title",
            Descendants = 9,
            Dead = true,
        };

        await store.SaveBatchAsync([original], [], null, cancellationToken);
        var loaded = await store.GetItemAsync(77, cancellationToken);

        Assert.NotNull(loaded);
        Assert.Equal(original.Id, loaded.Id);
        Assert.Equal(original.Type, loaded.Type);
        Assert.Equal(original.By, loaded.By);
        Assert.Equal(original.Time, loaded.Time);
        Assert.Equal(original.Text, loaded.Text);
        Assert.Equal(original.Parent, loaded.Parent);
        Assert.Equal(original.Poll, loaded.Poll);
        Assert.Equal(original.Url, loaded.Url);
        Assert.Equal(original.Score, loaded.Score);
        Assert.Equal(original.Title, loaded.Title);
        Assert.Equal(original.Descendants, loaded.Descendants);
        Assert.True(loaded.Dead);
        Assert.False(loaded.Deleted);
    }

    [Fact]
    public async Task SaveBatchAsync_StoresNullsForMissingFields()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await store.SaveBatchAsync([new HackerNewsItem { Id = 5, Time = 10 }], [], null, cancellationToken);
        var loaded = await store.GetItemAsync(5, cancellationToken);

        Assert.NotNull(loaded);
        Assert.Null(loaded.Type);
        Assert.Null(loaded.By);
        Assert.Null(loaded.Text);
        Assert.Null(loaded.Parent);
        Assert.Null(loaded.Url);
        Assert.Null(loaded.Score);
        Assert.Null(loaded.Title);
        Assert.Null(loaded.Descendants);
        Assert.Null(loaded.Poll);
    }

    [Fact]
    public async Task SaveBatchAsync_UpdatesExistingItems()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await store.SaveBatchAsync([Item(1) with { Score = 1 }], [], null, cancellationToken);
        await store.SaveBatchAsync([Item(1) with { Score = 99, Descendants = 4 }], [], null, cancellationToken);

        var loaded = await store.GetItemAsync(1, cancellationToken);
        Assert.NotNull(loaded);
        Assert.Equal(99, loaded.Score);
        Assert.Equal(4, loaded.Descendants);
        Assert.Equal(1, await store.CountItemsAsync(cancellationToken));
    }

    [Fact]
    public async Task SaveBatchAsync_DeletedItemKeepsPreviouslyArchivedContent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await store.SaveBatchAsync([Item(3) with { Text = "Original text" }], [], null, cancellationToken);
        await store.SaveBatchAsync([new HackerNewsItem { Id = 3, Time = 3, Type = "story", Deleted = true }], [], null, cancellationToken);

        var loaded = await store.GetItemAsync(3, cancellationToken);
        Assert.NotNull(loaded);
        Assert.True(loaded.Deleted);
        Assert.Equal("Original text", loaded.Text);
        Assert.Equal("user3", loaded.By);
    }

    [Fact]
    public async Task SaveBatchAsync_RecordsFailuresAndCountsAttempts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await store.SaveBatchAsync([], [new ItemFailure(9, "first")], null, cancellationToken);
        await store.SaveBatchAsync([], [new ItemFailure(9, "second")], null, cancellationToken);

        var failure = Assert.Single(await store.GetFailedItemsAsync(cancellationToken));
        Assert.Equal(9, failure.Id);
        Assert.Equal(2, failure.Attempts);
        Assert.Equal("second", failure.LastError);
        Assert.True(failure.LastAttemptAt > DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public async Task SaveBatchAsync_SuccessfulItemClearsItsFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);
        await store.SaveBatchAsync([], [new ItemFailure(4, "missing")], null, cancellationToken);

        await store.SaveBatchAsync([Item(4)], [], null, cancellationToken);

        Assert.Empty(await store.GetFailedItemsAsync(cancellationToken));
        Assert.NotNull(await store.GetItemAsync(4, cancellationToken));
    }

    [Fact]
    public async Task HighWaterMark_IsNullForEmptyDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        Assert.Null(await store.GetHighWaterMarkAsync(cancellationToken));
    }

    [Fact]
    public async Task HighWaterMark_NeverMovesBackwards()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await store.SetHighWaterMarkAsync(50, cancellationToken);
        await store.SaveBatchAsync([], [], 40, cancellationToken);
        Assert.Equal(50, await store.GetHighWaterMarkAsync(cancellationToken));

        await store.SaveBatchAsync([], [], 60, cancellationToken);
        Assert.Equal(60, await store.GetHighWaterMarkAsync(cancellationToken));
    }

    [Fact]
    public async Task HighWaterMark_PrefersRecordedStateOverMaximumItemId()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await store.SaveBatchAsync([Item(500)], [], null, cancellationToken);
        Assert.Equal(500, await store.GetHighWaterMarkAsync(cancellationToken));

        await store.SetHighWaterMarkAsync(800, cancellationToken);
        Assert.Equal(800, await store.GetHighWaterMarkAsync(cancellationToken));
    }

    [Fact]
    public async Task SetHighWaterMarkAsync_RejectsNegativeValues()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SetHighWaterMarkAsync(-1, cancellationToken));
    }

    [Fact]
    public async Task GetRetryableFailedItemIdsAsync_HonoursAttemptsAndLimit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);
        await store.SaveBatchAsync([], [new ItemFailure(30, "x"), new ItemFailure(10, "x"), new ItemFailure(20, "x")], null, cancellationToken);
        await store.SaveBatchAsync([], [new ItemFailure(20, "x"), new ItemFailure(20, "x")], null, cancellationToken);

        var retryable = await store.GetRetryableFailedItemIdsAsync(maxAttempts: 3, limit: 10, cancellationToken);
        var limited = await store.GetRetryableFailedItemIdsAsync(maxAttempts: 3, limit: 1, cancellationToken);

        Assert.Equal(new long[] { 10, 30 }, retryable);
        Assert.Equal(new long[] { 10 }, limited);
    }

    [Fact]
    public async Task GetItemAsync_ReturnsNullForUnknownItems()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        Assert.Null(await store.GetItemAsync(123, cancellationToken));
    }

    [Fact]
    public async Task SaveBatchAsync_CanceledBeforeStartWritesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveBatchAsync([Item(1), Item(2)], [], 2, cancellation.Token));

        Assert.Equal(0, await store.CountItemsAsync(cancellationToken));
        Assert.Null(await store.GetHighWaterMarkAsync(cancellationToken));
    }

    [Fact]
    public async Task Operations_HonourCancellation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);
        var canceled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.InitializeAsync(canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetHighWaterMarkAsync(canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetItemAsync(1, canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.CountItemsAsync(canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetRetryableFailedItemIdsAsync(1, 1, canceled));
    }

    [Fact]
    public async Task SaveBatchAsync_RejectsNullCollections()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await CreateInitializedStoreAsync(cancellationToken);

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.SaveBatchAsync(null!, [], null, cancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.SaveBatchAsync([], null!, null, cancellationToken));
    }

    private ItemStore CreateStore(string fileName = "items.sqlite") =>
        new(
            Options.Create(TestSettings.Create(_directory.Combine(fileName))),
            TimeProvider.System,
            NullLogger<ItemStore>.Instance);

    private async Task<ItemStore> CreateInitializedStoreAsync(CancellationToken cancellationToken)
    {
        var store = CreateStore();
        await store.InitializeAsync(cancellationToken);
        return store;
    }

    private static HackerNewsItem Item(long id) => new()
    {
        Id = id,
        Type = "story",
        By = $"user{id}",
        Time = SampleItems.BaseTime + id,
        Title = $"Story {id}",
        Url = $"https://example.com/{id}",
        Score = 1,
        Descendants = 0,
    };
}
