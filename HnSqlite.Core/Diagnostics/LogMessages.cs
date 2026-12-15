using HnSqlite.Core.Paths;
using Microsoft.Extensions.Logging;

namespace HnSqlite.Core.Diagnostics;

internal static partial class LogMessages
{
    [LoggerMessage(EventId = 1000, Level = LogLevel.Warning, Message = "Transient failure while requesting {Operation} on attempt {Attempt}; retrying in {Delay}")]
    public static partial void TransientRequestFailure(this ILogger logger, string operation, int attempt, TimeSpan delay, Exception exception);

    [LoggerMessage(EventId = 5000, Level = LogLevel.Information, Message = "Application folder {ApplicationDirectory}; user configuration {ConfigurationFile} (exists: {ConfigurationFileExists}); database {DatabasePath} ({DatabaseLocation})")]
    public static partial void StorageLocations(this ILogger logger, string applicationDirectory, string configurationFile, bool configurationFileExists, string databasePath, PathLocation databaseLocation);

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning, Message = "The database is stored next to the executable at {DatabasePath} instead of the standard data folder {DataDirectory}, because a database already exists there or the standard folder is not writable")]
    public static partial void UsingApplicationDirectory(this ILogger logger, string dataDirectory, string databasePath);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Warning, Message = "Found {StrayPath} in the working directory, but this database is not used. HnSqlite stores its database at {DatabasePath}. Stop HnSqlite and move the file there to keep that archive")]
    public static partial void StrayDatabaseFound(this ILogger logger, string strayPath, string databasePath);

    [LoggerMessage(EventId = 2000, Level = LogLevel.Information, Message = "Applied database migration {Version}: {Description}")]
    public static partial void MigrationApplied(this ILogger logger, int version, string description);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Database ready at {DatabasePath} with schema version {SchemaVersion}; high-water mark {HighWaterMark}")]
    public static partial void DatabaseReady(this ILogger logger, string databasePath, int schemaVersion, long? highWaterMark);

    [LoggerMessage(EventId = 3000, Level = LogLevel.Information, Message = "No previous progress found; starting after item {StartingPoint}")]
    public static partial void StartingPointEstablished(this ILogger logger, long startingPoint);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Catching up from item {FirstItemId} to {MaxItemId} ({PendingCount} items)")]
    public static partial void CatchingUp(this ILogger logger, long firstItemId, long maxItemId, long pendingCount);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Debug, Message = "Stored batch ending at {LastItemId}: {StoredCount} stored, {FailedCount} failed")]
    public static partial void BatchStored(this ILogger logger, long? lastItemId, int storedCount, int failedCount);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Debug, Message = "Could not fetch item {ItemId}: {Reason}")]
    public static partial void ItemFetchFailed(this ILogger logger, long itemId, string reason);

    [LoggerMessage(EventId = 3004, Level = LogLevel.Information, Message = "Ingestion cycle finished: {NewItemsStored} new stored, {NewItemsFailed} new failed, {RetriedItemsRecovered} retries recovered, {RetriedItemsFailed} retries failed; high-water mark {HighWaterMark} of {MaxItemId} in {Elapsed}")]
    public static partial void IngestionCompleted(this ILogger logger, int newItemsStored, int newItemsFailed, int retriedItemsRecovered, int retriedItemsFailed, long highWaterMark, long maxItemId, TimeSpan elapsed);

    [LoggerMessage(EventId = 3005, Level = LogLevel.Debug, Message = "No new items; latest item is {MaxItemId}")]
    public static partial void NoNewItems(this ILogger logger, long maxItemId);

    [LoggerMessage(EventId = 4000, Level = LogLevel.Information, Message = "Monitoring Hacker News every {PollInterval}")]
    public static partial void WorkerStarted(this ILogger logger, TimeSpan pollInterval);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "Stopped monitoring Hacker News")]
    public static partial void WorkerStopped(this ILogger logger);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Error, Message = "Ingestion cycle failed; the next cycle will try again")]
    public static partial void IngestionCycleFailed(this ILogger logger, Exception exception);
}
