using HnSqlite.Core.Configuration;
using HnSqlite.Core.HackerNews;
using HnSqlite.Core.Ingestion;
using HnSqlite.Core.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HnSqlite.Tests.Infrastructure;

public sealed class IngestionHarness : IAsyncDisposable
{
    private IngestionHarness(
        HackerNewsTestServer server,
        TemporaryDirectory directory,
        HnSqliteOptions settings,
        HttpClient httpClient,
        HackerNewsClient client,
        ItemStore store,
        ItemIngestor ingestor)
    {
        Server = server;
        Directory = directory;
        Settings = settings;
        HttpClient = httpClient;
        Client = client;
        Store = store;
        Ingestor = ingestor;
    }

    public HackerNewsTestServer Server { get; }

    public TemporaryDirectory Directory { get; }

    public HnSqliteOptions Settings { get; }

    public HttpClient HttpClient { get; }

    public HackerNewsClient Client { get; }

    public ItemStore Store { get; }

    public ItemIngestor Ingestor { get; }

    public static async Task<IngestionHarness> CreateAsync(
        CancellationToken cancellationToken,
        Action<HnSqliteOptions>? configure = null,
        bool initializeStore = true)
    {
        var server = await HackerNewsTestServer.StartAsync(cancellationToken);
        var directory = new TemporaryDirectory();
        var settings = TestSettings.Create(directory.Combine("hackernews.sqlite"), server.BaseAddress);
        configure?.Invoke(settings);

        var options = Options.Create(settings);
        var httpClient = HackerNewsClient.CreateHttpClient(settings);
        var client = new HackerNewsClient(httpClient, options, TimeProvider.System, NullLogger<HackerNewsClient>.Instance);
        var store = new ItemStore(options, TimeProvider.System, NullLogger<ItemStore>.Instance);
        var ingestor = new ItemIngestor(client, store, options, TimeProvider.System, NullLogger<ItemIngestor>.Instance);

        if (initializeStore)
        {
            await store.InitializeAsync(cancellationToken);
        }

        return new IngestionHarness(server, directory, settings, httpClient, client, store, ingestor);
    }

    public IngestionWorker CreateWorker() =>
        new(Store, Ingestor, Options.Create(Settings), TimeProvider.System, NullLogger<IngestionWorker>.Instance);

    public async ValueTask DisposeAsync()
    {
        HttpClient.Dispose();
        await Server.DisposeAsync();
        Directory.Dispose();
    }
}
