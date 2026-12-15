# Upgrading from 1.x

HnSqlite 2.x reads the database written by 1.x and continues where it stopped. No export
or import is needed.

## What happens on the first start

1. The database is switched to WAL mode.
2. Migration 2 adds the `Deleted`, `Dead`, `Poll` and `FetchedAt` columns to `Items` and
   creates `IngestionState` and `FailedItems`. Existing rows get `Deleted = 0` and
   `Dead = 0`. This takes a moment even for very large files.
3. Ingestion resumes after the highest id in `Items`, exactly like 1.x did on restart.
4. The file logger opens today's `logs-yyyy-MM-dd.txt` in the log folder and appends to it.

## Before you upgrade

- **Back up the database.** The migration is safe and transactional, but it changes the
  file so that 1.x-only tools would see extra columns.
- **Move old logs you want to keep.** 1.x wrote one line for every item and one line every
  30 seconds when nothing happened, without any limit. On a long-running server this can
  reach tens of gigabytes. 2.x keeps only the newest `FileLogging:RetainedFileCountLimit`
  files (14 by default) in the log folder and deletes older `logs-*.txt` files, including
  the ones 1.x wrote, the first time it opens a log file.
- **Stop 1.x.** Do not run both versions against the same file at the same time; both would
  fetch and write the same items.

## Where 2.x looks for the database

1.x created `hackernews.sqlite` in the working directory. 2.x does not use the working
directory at all: it uses the standard data folder (for example
`~/.local/share/hnsqlite/` or `/var/lib/hnsqlite/` for the packaged service), or the
folder of the executable as a fallback. Move the 1.x file there before the first start, or
point `HnSqlite:DatabasePath` at it with an absolute path. If you forget, 2.x starts a new
empty archive and logs a warning naming the old file it found in the working directory.
The README section [Using an existing database](../README.md#using-an-existing-database)
has the exact commands.

## Steps for a `dotnet run` systemd unit

```bash
sudo systemctl stop hnsqlite
cd ~/src/dotnet/hnsqlite/HnSqlite.Console
cp hackernews.sqlite ~/hackernews-v1-backup.sqlite
mkdir -p ~/hnsqlite-v1-logs && mv logs/*.txt ~/hnsqlite-v1-logs/
```

The recommended path is the packaged service: install it with
`sudo bash install-hnsqlite.sh --install-service` as described in the
[README](../README.md#install-on-debian-13-trixie), disable the old unit, and copy the
backup into `/var/lib/hnsqlite/hackernews.sqlite`. If you prefer to keep `dotnet run`,
add `--HnSqlite:DatabasePath=/absolute/path/to/hackernews.sqlite` to the command so that
the existing file is used. The .NET 11 SDK must be installed for `dotnet run`.

```bash
sudo systemctl start hnsqlite
journalctl -u hnsqlite -f
```

You should see `Applied database migration 2`, followed by
`Database ready at ... with schema version 2; high-water mark ...`.

## Behaviour changes

| Area | 1.x | 2.x |
| --- | --- | --- |
| Runtime | .NET 9 | .NET 11 |
| Scheduling | Timer callback; cycles could overlap | `PeriodicTimer`; one cycle at a time |
| Fetching | One item at a time | Parallel, `MaxConcurrency` at a time |
| Writes | One autocommit per item | One transaction per batch |
| Progress | `MAX(Id)` in memory | Stored high-water mark, same transaction as the items |
| Unavailable items | Skipped forever | Recorded and retried up to `MaxItemAttempts` times |
| Deleted items | Not stored | Stored with `Deleted = 1`; earlier content is kept |
| Dead items | Stored without a flag | Stored with `Dead = 1` |
| Errors | Message only | Full exception in the log; transient HTTP errors retried |
| Logging | Every item at full volume, unbounded files | Summary per cycle, rolling and bounded files |
| Configuration | Constants in code | `appsettings.json` (shipped and per-user), environment, command line |
| File locations | Working directory | XDG base directories or Windows known folders, executable folder as fallback |
| Shutdown | Process killed | Graceful, in-flight work cancelled cleanly |

## Rolling back

Stop 2.x and start 1.x against the same file. 1.x only touches the original columns, so it
keeps working; the extra columns and tables are ignored. To return to rollback-journal mode
run `PRAGMA journal_mode = DELETE;` in `sqlite3` while nothing else has the file open.
