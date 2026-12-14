namespace HnSqlite.Core.Storage;

public static class SchemaMigrations
{
    public static IReadOnlyList<SchemaMigration> All { get; } =
    [
        new(
            1,
            "Create the Items table used by HnSqlite 1.x",
            [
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
                );
                """,
            ]),
        new(
            2,
            "Add item flags, ingestion state and failed item tracking",
            [
                "ALTER TABLE Items ADD COLUMN Deleted INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE Items ADD COLUMN Dead INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE Items ADD COLUMN Poll INTEGER;",
                "ALTER TABLE Items ADD COLUMN FetchedAt INTEGER;",
                """
                CREATE TABLE IF NOT EXISTS IngestionState (
                    Key TEXT PRIMARY KEY NOT NULL,
                    Value INTEGER NOT NULL
                );
                """,
                """
                CREATE TABLE IF NOT EXISTS FailedItems (
                    Id INTEGER PRIMARY KEY,
                    Attempts INTEGER NOT NULL,
                    LastError TEXT,
                    LastAttemptAt INTEGER NOT NULL
                );
                """,
            ]),
    ];

    public static int LatestVersion => All[^1].Version;
}
