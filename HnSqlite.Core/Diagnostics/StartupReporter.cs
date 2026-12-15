using HnSqlite.Core.Configuration;
using HnSqlite.Core.Paths;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Diagnostics;

public sealed class StartupReporter(
    HnSqlitePaths paths,
    IOptions<HnSqliteOptions> options,
    ILogger<StartupReporter> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var settings = options.Value;
        var userConfiguration = paths.ConfigurationDirectory is null
            ? null
            : Path.Combine(paths.ConfigurationDirectory, HnSqlitePaths.ConfigurationFileName);

        logger.StorageLocations(
            paths.ApplicationDirectory,
            userConfiguration ?? "(none)",
            userConfiguration is not null && File.Exists(userConfiguration),
            settings.DatabasePath,
            settings.DatabaseLocation);

        if (settings.DatabaseLocation == PathLocation.ApplicationDirectory && paths.DataDirectory is not null)
        {
            logger.UsingApplicationDirectory(paths.DataDirectory, settings.DatabasePath);
        }

        var stray = FindStrayDatabase(settings.DatabasePath);
        if (stray is not null)
        {
            logger.StrayDatabaseFound(stray, settings.DatabasePath);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public string? FindStrayDatabase(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var candidate = Path.Combine(paths.WorkingDirectory, Path.GetFileName(databasePath));
        return File.Exists(candidate) && !HnSqlitePaths.PathsEqual(candidate, databasePath) ? candidate : null;
    }
}
