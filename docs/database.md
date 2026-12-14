# Database

HnSqlite stores everything in one SQLite file, `hackernews.sqlite` by default.

## Schema

### `Items`

One row per Hacker News item.

| Column | Type | Source | Notes |
| --- | --- | --- | --- |
| `Id` | `INTEGER PRIMARY KEY` | `id` | |
| `Type` | `TEXT` | `type` | `story`, `comment`, `job`, `poll` or `pollopt` |
| `By` | `TEXT` | `by` | Author |
| `Time` | `INTEGER` | `time` | Unix seconds |
| `Text` | `TEXT` | `text` | HTML |
| `Parent` | `INTEGER` | `parent` | For comments |
| `Url` | `TEXT` | `url` | For stories |
| `Score` | `INTEGER` | `score` | At the time the item was fetched |
| `Title` | `TEXT` | `title` | |
| `Descendants` | `INTEGER` | `descendants` | Comment count at fetch time |
| `Deleted` | `INTEGER` | `deleted` | `1` when the API reports the item as deleted |
| `Dead` | `INTEGER` | `dead` | `1` when the item is dead (flagged or killed) |
| `Poll` | `INTEGER` | `poll` | For poll options |
| `FetchedAt` | `INTEGER` | | Unix seconds when HnSqlite last wrote the row |

The first ten columns are exactly the 1.x schema. `kids` and `parts` are not stored: they
can be rebuilt from `Parent` and `Poll`.

When an item is written again, non-null values replace stored values and null values keep
the stored value. A deleted item therefore keeps the text that was archived before it was
deleted, with `Deleted = 1`.

### `IngestionState`

| Column | Type | Notes |
| --- | --- | --- |
| `Key` | `TEXT PRIMARY KEY` | |
| `Value` | `INTEGER` | |

The only key is `HighWaterMark`: every id up to and including this value has been attempted.
The value only ever increases.

### `FailedItems`

| Column | Type | Notes |
| --- | --- | --- |
| `Id` | `INTEGER PRIMARY KEY` | Item id |
| `Attempts` | `INTEGER` | Number of cycles that failed to fetch it |
| `LastError` | `TEXT` | Last error message |
| `LastAttemptAt` | `INTEGER` | Unix seconds |

A row disappears as soon as the item is stored successfully.

## Migrations

The schema version is kept in SQLite's `PRAGMA user_version`. On startup `ItemStore`
applies every migration in `SchemaMigrations.All` with a higher version than the file's,
each in its own transaction together with the version bump.

| Version | Change |
| --- | --- |
| 1 | `CREATE TABLE IF NOT EXISTS Items (...)` – the 1.x schema |
| 2 | Adds `Deleted`, `Dead`, `Poll`, `FetchedAt`, `IngestionState` and `FailedItems` |

A 1.x database has `user_version = 0` and already has `Items`, so version 1 does nothing and
version 2 adds the new columns. `ALTER TABLE ... ADD COLUMN` with a constant default only
changes the schema, so the upgrade is instant even for multi-gigabyte files.

To add a migration, append a `SchemaMigration` with the next version number. Never edit a
migration that has been released. `SchemaMigrationsTests` checks that versions are
contiguous.

## Journal mode

The database is switched to WAL (`PRAGMA journal_mode = WAL`). You will see
`hackernews.sqlite-wal` and `hackernews.sqlite-shm` next to the database while the program
runs. Copy all three files, or stop the program first, when backing up. The 1.x
`hackernews.sqlite-journal` file is no longer used and can be deleted once 2.x has started
successfully.

## Useful queries

Open the archive while HnSqlite is running:

```bash
sqlite3 hackernews.sqlite
```

Progress:

```sql
SELECT Value AS HighWaterMark FROM IngestionState WHERE Key = 'HighWaterMark';
SELECT COUNT(*) AS Items, MAX(Id) AS Newest FROM Items;
```

Items per type for the last day:

```sql
SELECT Type, COUNT(*) FROM Items
WHERE Time >= CAST(strftime('%s', 'now', '-1 day') AS INTEGER)
GROUP BY Type ORDER BY 2 DESC;
```

Top stories stored in the last day:

```sql
SELECT Id, Score, Title, Url FROM Items
WHERE Type = 'story' AND Time >= CAST(strftime('%s', 'now', '-1 day') AS INTEGER)
ORDER BY Score DESC LIMIT 20;
```

A comment thread, depth first:

```sql
WITH RECURSIVE Thread(Id, Depth) AS (
    SELECT Id, 0 FROM Items WHERE Id = 8863
    UNION ALL
    SELECT Items.Id, Thread.Depth + 1 FROM Items JOIN Thread ON Items.Parent = Thread.Id
)
SELECT Thread.Depth, Items.By, substr(Items.Text, 1, 80) FROM Thread JOIN Items USING (Id);
```

Items that are still failing or were abandoned:

```sql
SELECT Id, Attempts, LastError, datetime(LastAttemptAt, 'unixepoch') FROM FailedItems ORDER BY Id;
```

Give abandoned items another chance on the next cycle:

```sql
UPDATE FailedItems SET Attempts = 0;
```

## Indexes

Only the primary keys exist, because ingestion never needs more. For analysis, add indexes
yourself; HnSqlite does not mind extra indexes:

```sql
CREATE INDEX IF NOT EXISTS IX_Items_Parent ON Items (Parent);
CREATE INDEX IF NOT EXISTS IX_Items_Type_Time ON Items (Type, Time);
CREATE INDEX IF NOT EXISTS IX_Items_By ON Items (By);
```

Building an index on a large archive takes a while and roughly doubles the space used by
the indexed columns.
