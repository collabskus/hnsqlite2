using HnSqlite.Core.Configuration;
using HnSqlite.Core.DependencyInjection;
using HnSqlite.Core.Diagnostics;
using HnSqlite.Core.Logging;
using HnSqlite.Core.Paths;
using HnSqlite.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Tests.Diagnostics;

public sealed class StartupReporterTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task StartAsync_LogsWhereTheDatabaseLives()
    {
        var paths = TestPaths.Create(_directory);

        var log = await RunReporterAsync(paths, new Dictionary<string, string?>());

        Assert.Contains(Path.Combine(paths.DataDirectory!, "hackernews.sqlite"), log, StringComparison.Ordinal);
        Assert.Contains("Standard", log, StringComparison.Ordinal);
        Assert.DoesNotContain("WARN", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WarnsAboutADatabaseLeftInTheWorkingDirectory()
    {
        var paths = TestPaths.Create(_directory);
        Directory.CreateDirectory(paths.WorkingDirectory);
        var stray = Path.Combine(paths.WorkingDirectory, "hackernews.sqlite");
        File.WriteAllText(stray, string.Empty);

        var log = await RunReporterAsync(paths, new Dictionary<string, string?>());

        Assert.Contains("WARN", log, StringComparison.Ordinal);
        Assert.Contains($"Found {stray} in the working directory", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WarnsWhenTheDatabaseIsNextToTheExecutable()
    {
        var blocker = TestPaths.CreateBlockingFile(_directory, "blocked-data");
        var paths = new HnSqlitePaths(_directory.Combine("app"), _directory.Combine("work"), null, null, Path.Combine(blocker, "hnsqlite"), null);

        var log = await RunReporterAsync(paths, new Dictionary<string, string?>());

        Assert.Contains("stored next to the executable", log, StringComparison.Ordinal);
    }

    [Fact]
    public void FindStrayDatabase_IgnoresTheDatabaseItself()
    {
        var paths = new HnSqlitePaths(_directory.Combine("app"), _directory.FullPath, null, null, null, null);
        var database = _directory.Combine("hackernews.sqlite");
        File.WriteAllText(database, string.Empty);
        using var provider = BuildProvider(paths, new Dictionary<string, string?> { ["HnSqlite:DatabasePath"] = database });
        var reporter = provider.GetServices<IHostedService>().OfType<StartupReporter>().Single();

        Assert.Null(reporter.FindStrayDatabase(database));
    }

    [Fact]
    public void RelativeSettings_AreResolvedThroughThePaths()
    {
        var paths = TestPaths.Create(_directory);
        using var provider = BuildProvider(paths, new Dictionary<string, string?>
        {
            ["HnSqlite:DatabasePath"] = "archive.sqlite",
            ["FileLogging:Directory"] = "logs",
        });

        var database = provider.GetRequiredService<IOptions<HnSqliteOptions>>().Value;
        var logging = provider.GetRequiredService<IOptions<FileLoggingOptions>>().Value;

        Assert.Equal(Path.Combine(paths.DataDirectory!, "archive.sqlite"), database.DatabasePath);
        Assert.Equal(PathLocation.Standard, database.DatabaseLocation);
        Assert.Equal(Path.Combine(paths.StateDirectory!, "logs"), logging.Directory);
        Assert.Equal(PathLocation.Standard, logging.DirectoryLocation);
    }

    [Fact]
    public void LocationProperties_AreNotBoundFromConfiguration()
    {
        var paths = TestPaths.Create(_directory);
        using var provider = BuildProvider(paths, new Dictionary<string, string?>
        {
            ["HnSqlite:DatabasePath"] = _directory.Combine("explicit.sqlite"),
            ["HnSqlite:DatabaseLocation"] = "ApplicationDirectory",
        });

        var database = provider.GetRequiredService<IOptions<HnSqliteOptions>>().Value;

        Assert.Equal(PathLocation.Explicit, database.DatabaseLocation);
    }

    private async Task<string> RunReporterAsync(HnSqlitePaths paths, Dictionary<string, string?> values)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var logDirectory = _directory.Combine("reporter-logs");
        values.TryAdd("FileLogging:Directory", logDirectory);

        using (var provider = BuildProvider(paths, values))
        {
            var reporter = provider.GetServices<IHostedService>().OfType<StartupReporter>().Single();
            await reporter.StartAsync(cancellationToken);
            await reporter.StopAsync(cancellationToken);
        }

        return string.Concat(Directory.GetFiles(logDirectory, FileLogNaming.SearchPattern).Select(static file => File.ReadAllText(file)));
    }

    private static ServiceProvider BuildProvider(HnSqlitePaths paths, Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Information).AddHnSqliteFileLogging(configuration));
        services.AddHnSqlite(configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
