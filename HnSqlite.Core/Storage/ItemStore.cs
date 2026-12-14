using System.Globalization;
using HnSqlite.Core.Configuration;
using HnSqlite.Core.Diagnostics;
using HnSqlite.Core.HackerNews;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Storage;

public sealed class ItemStore
{
    public const string HighWaterMarkKey = "HighWaterMark";

    private const string UpsertItemSql =
        """
        INSERT INTO Items (Id, Type, By, Time, Text, Parent, Url, Score, Title, Descendants, Deleted, Dead, Poll, FetchedAt)
        VALUES ($id, $type, $by, $time, $text, $parent, $url, $score, $title, $descendants, $deleted, $dead, $poll, $fetchedAt)
        ON CONFLICT (Id) DO UPDATE SET
            Type = COALESCE(excluded.Type, Items.Type),
            By = COALESCE(excluded.By, Items.By),
            Time = COALESCE(excluded.Time, Items.Time),
            Text = COALESCE(excluded.Text, Items.Text),
            Parent = COALESCE(excluded.Parent, Items.Parent),
            Url = COALESCE(excluded.Url, Items.Url),
            Score = COALESCE(excluded.Score, Items.Score),
            Title = COALESCE(excluded.Title, Items.Title),
            Descendants = COALESCE(excluded.Descendants, Items.Descendants),
            Deleted = excluded.Deleted,
            Dead = excluded.Dead,
            Poll = COALESCE(excluded.Poll, Items.Poll),
            FetchedAt = excluded.FetchedAt;
        """;

    private const string RecordFailureSql =
        """
        INSERT INTO FailedItems (Id, Attempts, LastError, LastAttemptAt)
        VALUES ($id, 1, $error, $attemptedAt)
        ON CONFLICT (Id) DO UPDATE SET
            Attempts = FailedItems.Attempts + 1,
            LastError = excluded.LastError,
            LastAttemptAt = excluded.LastAttemptAt;
        """;

    private const string UpsertHighWaterMarkSql =
        """
        INSERT INTO IngestionState (Key, Value)
        VALUES ($key, $value)
        ON CONFLICT (Key) DO UPDATE SET Value = MAX(IngestionState.Value, excluded.Value);
        """;

    private const string SelectItemSql =
        """
        SELECT Id, Type, By, Time, Text, Parent, Url, Score, Title, Descendants, Deleted, Dead, Poll
        FROM Items
        WHERE Id = $id;
        """;

    private readonly string _connectionString;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ItemStore> _logger;

    public ItemStore(IOptions<HnSqliteOptions> options, TimeProvider timeProvider, ILogger<ItemStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        DatabasePath = Path.GetFullPath(options.Value.DatabasePath);
        _timeProvider = timeProvider;
        _logger = logger;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 60,
        }.ToString();
    }

    public string DatabasePath { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, "PRAGMA journal_mode = WAL;", cancellationToken).ConfigureAwait(false);

        var currentVersion = await ReadSchemaVersionAsync(connection, cancellationToken).ConfigureAwait(false);

        foreach (var migration in SchemaMigrations.All)
        {
            if (migration.Version <= currentVersion)
            {
                continue;
            }

            using var transaction = connection.BeginTransaction();

            foreach (var statement in migration.Statements)
            {
                await ExecuteNonQueryAsync(connection, transaction, statement, cancellationToken).ConfigureAwait(false);
            }

            var setVersion = string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {migration.Version};");
            await ExecuteNonQueryAsync(connection, transaction, setVersion, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            currentVersion = migration.Version;
            _logger.MigrationApplied(migration.Version, migration.Description);
        }

        var highWaterMark = await ReadHighWaterMarkAsync(connection, cancellationToken).ConfigureAwait(false);
        _logger.DatabaseReady(DatabasePath, currentVersion, highWaterMark);
    }

    public async Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadSchemaVersionAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    public async Task<long?> GetHighWaterMarkAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadHighWaterMarkAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetHighWaterMarkAsync(long value, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await UpsertHighWaterMarkAsync(connection, null, value, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveBatchAsync(
        IReadOnlyCollection<HackerNewsItem> items,
        IReadOnlyCollection<ItemFailure> failures,
        long? highWaterMark,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(failures);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var now = _timeProvider.GetUtcNow().ToUnixTimeSeconds();

        if (items.Count > 0)
        {
            await using var upsert = CreateUpsertItemCommand(connection, transaction);
            await using var clearFailure = connection.CreateCommand();
            clearFailure.Transaction = transaction;
            clearFailure.CommandText = "DELETE FROM FailedItems WHERE Id = $id;";
            var clearId = clearFailure.Parameters.Add("$id", SqliteType.Integer);

            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                BindItem(upsert, item, now);
                await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                clearId.Value = item.Id;
                await clearFailure.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        if (failures.Count > 0)
        {
            await using var record = connection.CreateCommand();
            record.Transaction = transaction;
            record.CommandText = RecordFailureSql;
            var id = record.Parameters.Add("$id", SqliteType.Integer);
            var error = record.Parameters.Add("$error", SqliteType.Text);
            var attemptedAt = record.Parameters.Add("$attemptedAt", SqliteType.Integer);

            foreach (var failure in failures)
            {
                cancellationToken.ThrowIfCancellationRequested();
                id.Value = failure.Id;
                error.Value = failure.Reason;
                attemptedAt.Value = now;
                await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        if (highWaterMark is { } mark)
        {
            await UpsertHighWaterMarkAsync(connection, transaction, mark, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<long>> GetRetryableFailedItemIdsAsync(int maxAttempts, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM FailedItems WHERE Attempts < $maxAttempts ORDER BY Id LIMIT $limit;";
        command.Parameters.AddWithValue("$maxAttempts", maxAttempts);
        command.Parameters.AddWithValue("$limit", limit);

        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    public async Task<IReadOnlyList<FailedItem>> GetFailedItemsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Attempts, LastError, LastAttemptAt FROM FailedItems ORDER BY Id;";

        var failedItems = new List<FailedItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            failedItems.Add(new FailedItem(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3))));
        }

        return failedItems;
    }

    public async Task<HackerNewsItem?> GetItemAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SelectItemSql;
        command.Parameters.AddWithValue("$id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new HackerNewsItem
        {
            Id = reader.GetInt64(0),
            Type = GetNullableString(reader, 1),
            By = GetNullableString(reader, 2),
            Time = reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
            Text = GetNullableString(reader, 4),
            Parent = GetNullableInt64(reader, 5),
            Url = GetNullableString(reader, 6),
            Score = GetNullableInt32(reader, 7),
            Title = GetNullableString(reader, 8),
            Descendants = GetNullableInt32(reader, 9),
            Deleted = !reader.IsDBNull(10) && reader.GetInt64(10) != 0,
            Dead = !reader.IsDBNull(11) && reader.GetInt64(11) != 0,
            Poll = GetNullableInt64(reader, 12),
        };
    }

    public async Task<long> CountItemsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Items;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, null, "PRAGMA synchronous = NORMAL;", cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ReadSchemaVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static async Task<long?> ReadHighWaterMarkAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT COALESCE(
                (SELECT Value FROM IngestionState WHERE Key = $key),
                (SELECT MAX(Id) FROM Items));
            """;
        command.Parameters.AddWithValue("$key", HighWaterMarkKey);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is null or DBNull ? null : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static async Task UpsertHighWaterMarkAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        long value,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = UpsertHighWaterMarkSql;
        command.Parameters.AddWithValue("$key", HighWaterMarkKey);
        command.Parameters.AddWithValue("$value", value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static SqliteCommand CreateUpsertItemCommand(SqliteConnection connection, SqliteTransaction transaction)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = UpsertItemSql;
        command.Parameters.Add("$id", SqliteType.Integer);
        command.Parameters.Add("$type", SqliteType.Text);
        command.Parameters.Add("$by", SqliteType.Text);
        command.Parameters.Add("$time", SqliteType.Integer);
        command.Parameters.Add("$text", SqliteType.Text);
        command.Parameters.Add("$parent", SqliteType.Integer);
        command.Parameters.Add("$url", SqliteType.Text);
        command.Parameters.Add("$score", SqliteType.Integer);
        command.Parameters.Add("$title", SqliteType.Text);
        command.Parameters.Add("$descendants", SqliteType.Integer);
        command.Parameters.Add("$deleted", SqliteType.Integer);
        command.Parameters.Add("$dead", SqliteType.Integer);
        command.Parameters.Add("$poll", SqliteType.Integer);
        command.Parameters.Add("$fetchedAt", SqliteType.Integer);
        return command;
    }

    private static void BindItem(SqliteCommand command, HackerNewsItem item, long fetchedAt)
    {
        var parameters = command.Parameters;
        parameters["$id"].Value = item.Id;
        parameters["$type"].Value = ToDbValue(item.Type);
        parameters["$by"].Value = ToDbValue(item.By);
        parameters["$time"].Value = item.Time;
        parameters["$text"].Value = ToDbValue(item.Text);
        parameters["$parent"].Value = ToDbValue(item.Parent);
        parameters["$url"].Value = ToDbValue(item.Url);
        parameters["$score"].Value = ToDbValue(item.Score);
        parameters["$title"].Value = ToDbValue(item.Title);
        parameters["$descendants"].Value = ToDbValue(item.Descendants);
        parameters["$deleted"].Value = item.Deleted ? 1L : 0L;
        parameters["$dead"].Value = item.Dead ? 1L : 0L;
        parameters["$poll"].Value = ToDbValue(item.Poll);
        parameters["$fetchedAt"].Value = fetchedAt;
    }

    private static object ToDbValue(object? value) => value ?? DBNull.Value;

    private static string? GetNullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static long? GetNullableInt64(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    private static int? GetNullableInt32(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
}
