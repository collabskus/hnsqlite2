using Microsoft.Data.Sqlite;

namespace HnSqlite.Tests.Infrastructure;

public static class LegacyDatabase
{
    public const string CreateTableSql =
        """
        CREATE TABLE IF NOT EXISTS Items (
            Id INTEGER PRIMARY KEY,
            Type TEXT,
            By TEXT,
            Time INTEGER,
            Text TEXT,
            Parent INTEGER,
            Url TEXT,
            Score INTEGER,
            Title TEXT,
            Descendants INTEGER
        )
        """;

    public static async Task CreateAsync(string path, IEnumerable<long> storyIds, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(path, cancellationToken);
        await ExecuteAsync(connection, CreateTableSql, cancellationToken);

        foreach (var id in storyIds)
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT OR REPLACE INTO Items (Id, Type, By, Time, Text, Parent, Url, Score, Title, Descendants)
                VALUES ($id, 'story', $by, $time, NULL, NULL, $url, 1, $title, 0)
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$by", $"legacy{id}");
            command.Parameters.AddWithValue("$time", SampleItems.BaseTime + id);
            command.Parameters.AddWithValue("$url", $"https://legacy.example.com/{id}");
            command.Parameters.AddWithValue("$title", $"Legacy {id}");
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public static async Task<SqliteConnection> OpenAsync(string path, CancellationToken cancellationToken)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<object?> ScalarAsync(string path, string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(path, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
