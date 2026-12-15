using HnSqlite.Core.Configuration;
using HnSqlite.Core.DependencyInjection;
using HnSqlite.Core.Diagnostics;
using HnSqlite.Core.HackerNews;
using HnSqlite.Core.Ingestion;
using HnSqlite.Core.Logging;
using HnSqlite.Core.Paths;
using HnSqlite.Core.Storage;
using HnSqlite.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Tests.DependencyInjection;

public sealed class ServiceRegistrationTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void AddHnSqlite_RegistersResolvableServices()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>());

        Assert.NotNull(provider.GetRequiredService<HackerNewsClient>());
        Assert.NotNull(provider.GetRequiredService<ItemStore>());
        Assert.NotNull(provider.GetRequiredService<ItemIngestor>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.Contains(provider.GetServices<IHostedService>(), static service => service is IngestionWorker);
        Assert.Contains(provider.GetServices<IHostedService>(), static service => service is StartupReporter);
    }

    [Fact]
    public void AddHnSqlite_ServicesAreSingletons()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>());

        Assert.Same(provider.GetRequiredService<ItemStore>(), provider.GetRequiredService<ItemStore>());
        Assert.Same(provider.GetRequiredService<HackerNewsClient>(), provider.GetRequiredService<HackerNewsClient>());
    }

    [Fact]
    public void AddHnSqlite_BindsConfiguration()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["HnSqlite:BatchSize"] = "7",
            ["HnSqlite:PollInterval"] = "00:00:05",
            ["HnSqlite:BaseAddress"] = "http://localhost:1234/v0/",
            ["HnSqlite:RequestTimeout"] = "00:00:12",
        });

        var options = provider.GetRequiredService<IOptions<HnSqliteOptions>>().Value;
        var httpClient = provider.GetRequiredKeyedService<HttpClient>(HackerNewsClient.HttpClientKey);

        Assert.Equal(7, options.BatchSize);
        Assert.Equal(TimeSpan.FromSeconds(5), options.PollInterval);
        Assert.Equal(new Uri("http://localhost:1234/v0/"), httpClient.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(12), httpClient.Timeout);
    }

    [Fact]
    public void AddHnSqlite_RejectsInvalidConfiguration()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["HnSqlite:BatchSize"] = "0",
        });

        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<HnSqliteOptions>>().Value);

        Assert.Contains("BatchSize", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddHnSqliteFileLogging_RegistersTheFileProvider()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>());

        Assert.Contains(provider.GetServices<ILoggerProvider>(), static loggerProvider => loggerProvider is FileLoggerProvider);
    }

    [Fact]
    public void Registration_IsIdempotent()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddHnSqlite(configuration);
        services.AddHnSqlite(configuration);

        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(ItemStore));
        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IValidateOptions<HnSqliteOptions>));
        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IPostConfigureOptions<HnSqliteOptions>));
        Assert.Single(services, static descriptor => descriptor.ImplementationType == typeof(StartupReporter));
        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(HnSqlitePaths));
    }

    [Fact]
    public void Extensions_RejectNullArguments()
    {
        var configuration = new ConfigurationBuilder().Build();

        Assert.Throws<ArgumentNullException>(() => HnSqliteServiceCollectionExtensions.AddHnSqlite(null!, configuration));
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddHnSqlite(null!));
    }

    [Fact]
    public async Task Host_RunsEndToEndAgainstALocalApi()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = await HackerNewsTestServer.StartAsync(cancellationToken);
        server.SetStories(1, 50);
        server.MaxItemId = 50;
        var databasePath = _directory.Combine("host.sqlite");
        var logDirectory = _directory.Combine("logs");

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["HnSqlite:BaseAddress"] = server.BaseAddress.ToString(),
            ["HnSqlite:DatabasePath"] = databasePath,
            ["HnSqlite:PollInterval"] = "00:00:00.100",
            ["HnSqlite:InitialBackfillCount"] = "25",
            ["HnSqlite:RetryBaseDelay"] = "00:00:00.010",
            ["FileLogging:Directory"] = logDirectory,
        });
        builder.Services.AddSingleton(TestPaths.Create(_directory));
        builder.Services.AddHnSqlite(builder.Configuration);
        builder.Logging.AddHnSqliteFileLogging(builder.Configuration);

        long storedItems;
        using (var host = builder.Build())
        {
            await host.StartAsync(cancellationToken);
            var store = host.Services.GetRequiredService<ItemStore>();
            await Eventually.SucceedsAsync(async () => await store.GetHighWaterMarkAsync(cancellationToken) == 50, TimeSpan.FromSeconds(20), cancellationToken);
            storedItems = await store.CountItemsAsync(cancellationToken);
            await host.StopAsync(cancellationToken);
        }

        Assert.Equal(25, storedItems);
        var logFiles = Directory.GetFiles(logDirectory, FileLogNaming.SearchPattern);
        Assert.NotEmpty(logFiles);
        Assert.Contains("Monitoring Hacker News", string.Concat(logFiles.Select(static file => File.ReadAllText(file))), StringComparison.Ordinal);
    }

    private ServiceProvider BuildProvider(Dictionary<string, string?> values)
    {
        values.TryAdd("HnSqlite:DatabasePath", _directory.Combine("di.sqlite"));
        values.TryAdd("FileLogging:Directory", _directory.Combine("di-logs"));

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton(TestPaths.Create(_directory));
        services.AddLogging(logging => logging.AddHnSqliteFileLogging(configuration));
        services.AddHnSqlite(configuration);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
