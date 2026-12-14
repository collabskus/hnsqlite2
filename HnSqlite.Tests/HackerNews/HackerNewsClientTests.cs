using System.Diagnostics;
using System.Net;
using HnSqlite.Core.HackerNews;
using HnSqlite.Tests.Infrastructure;

namespace HnSqlite.Tests.HackerNews;

public sealed class HackerNewsClientTests
{
    [Fact]
    public async Task GetMaxItemIdAsync_ReturnsServerValue()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);
        harness.Server.MaxItemId = 46_000_123;

        var maxItemId = await harness.Client.GetMaxItemIdAsync(cancellationToken);

        Assert.Equal(46_000_123, maxItemId);
    }

    [Fact]
    public async Task GetItemAsync_ReturnsParsedItem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);
        harness.Server.SetItem(12, SampleItems.Story(12, "Hello"));

        var item = await harness.Client.GetItemAsync(12, cancellationToken);

        Assert.NotNull(item);
        Assert.Equal(12, item.Id);
        Assert.Equal("Hello", item.Title);
    }

    [Fact]
    public async Task GetItemAsync_ReturnsNullWhenApiReturnsNull()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);

        var item = await harness.Client.GetItemAsync(999, cancellationToken);

        Assert.Null(item);
        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(999)));
    }

    [Fact]
    public async Task GetItemAsync_RejectsNegativeIds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Client.GetItemAsync(-1, cancellationToken));
    }

    [Fact]
    public async Task TransientFailures_AreRetriedUntilSuccess()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.MaxRequestRetries = 2, initializeStore: false);
        harness.Server.SetItem(5, SampleItems.Story(5));
        harness.Server.FailTransiently(HackerNewsTestServer.ItemPath(5), 2);

        var item = await harness.Client.GetItemAsync(5, cancellationToken);

        Assert.NotNull(item);
        Assert.Equal(3, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(5)));
    }

    [Fact]
    public async Task TransientFailures_GiveUpAfterConfiguredRetries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.MaxRequestRetries = 2, initializeStore: false);
        harness.Server.FailTransiently(HackerNewsTestServer.MaxItemPath, 10);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Client.GetMaxItemIdAsync(cancellationToken));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
        Assert.Equal(3, harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath));
    }

    [Fact]
    public async Task ZeroRetries_MakesExactlyOneRequest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, options => options.MaxRequestRetries = 0, initializeStore: false);
        harness.Server.FailTransiently(HackerNewsTestServer.MaxItemPath, 1);

        await Assert.ThrowsAsync<HttpRequestException>(() => harness.Client.GetMaxItemIdAsync(cancellationToken));

        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath));
    }

    [Fact]
    public async Task PermanentFailures_AreNotRetried()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);
        harness.Server.SetStatus(HackerNewsTestServer.ItemPath(8), HttpStatusCode.NotFound);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Client.GetItemAsync(8, cancellationToken));

        Assert.Equal(HttpStatusCode.NotFound, exception.StatusCode);
        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.ItemPath(8)));
    }

    [Fact]
    public async Task RequestTimeouts_AreRetriedAndThenSurface()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(
            cancellationToken,
            options =>
            {
                options.MaxRequestRetries = 1;
                options.RequestTimeout = TimeSpan.FromMilliseconds(200);
            },
            initializeStore: false);
        harness.Server.ResponseDelay = TimeSpan.FromSeconds(5);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Client.GetMaxItemIdAsync(cancellationToken));

        Assert.Equal(2, harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath));
    }

    [Fact]
    public async Task CallerCancellation_StopsPromptlyWithoutRetrying()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);
        harness.Server.ResponseDelay = TimeSpan.FromSeconds(30);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(200));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Client.GetMaxItemIdAsync(cancellation.Token));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.Equal(1, harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath));
    }

    [Fact]
    public async Task AlreadyCanceledToken_MakesNoRequest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await IngestionHarness.CreateAsync(cancellationToken, initializeStore: false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Client.GetMaxItemIdAsync(new CancellationToken(canceled: true)));

        Assert.Equal(0, harness.Server.GetRequestCount(HackerNewsTestServer.MaxItemPath));
    }

    [Fact]
    public void CreateHttpClient_AppliesSettings()
    {
        var settings = TestSettings.Create("unused.sqlite", new Uri("https://example.com/v0/"));
        settings.RequestTimeout = TimeSpan.FromSeconds(7);

        using var client = HackerNewsClient.CreateHttpClient(settings);

        Assert.Equal(new Uri("https://example.com/v0/"), client.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(7), client.Timeout);
        Assert.Contains(client.DefaultRequestHeaders.UserAgent, value => value.Product?.Name == HackerNewsClient.ProductName);
    }

    [Fact]
    public void GetItemUri_IsRelativeToBaseAddress()
    {
        var uri = HackerNewsClient.GetItemUri(8863);

        Assert.False(uri.IsAbsoluteUri);
        Assert.Equal(new Uri("https://hacker-news.firebaseio.com/v0/item/8863.json"), new Uri(new Uri("https://hacker-news.firebaseio.com/v0/"), uri));
    }

    [Fact(Explicit = true)]
    public async Task LiveApi_ReturnsTheFirstItem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = new HnSqlite.Core.Configuration.HnSqliteOptions();
        using var httpClient = HackerNewsClient.CreateHttpClient(settings);
        var client = new HackerNewsClient(
            httpClient,
            Microsoft.Extensions.Options.Options.Create(settings),
            TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HackerNewsClient>.Instance);

        var maxItemId = await client.GetMaxItemIdAsync(cancellationToken);
        var first = await client.GetItemAsync(1, cancellationToken);

        Assert.True(maxItemId > 40_000_000);
        Assert.NotNull(first);
        Assert.Equal("story", first.Type);
    }
}
