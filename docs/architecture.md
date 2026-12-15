# Architecture

HnSqlite is a .NET generic host with one hosted service. All the behaviour lives in the
`HnSqlite.Core` library so that it can be tested directly. `HnSqlite.Console` only builds
and runs the host.

## Components

```
HnSqlite.Console/Program.cs
  ├─ HnSqlitePaths                    XDG / Windows folders, executable-folder fallback
  └─ Host (configuration, logging, systemd and Windows service integration)
       ├─ AddHnSqlite(...)             HnSqlite.Core.DependencyInjection
       │    ├─ HnSqliteOptions         + HnSqliteOptionsPathResolver, HnSqliteOptionsValidator
       │    ├─ StartupReporter         logs where configuration and the database live
       │    ├─ HttpClient (keyed)      SocketsHttpHandler, timeout, user agent
       │    ├─ HackerNewsClient        maxitem.json and item/{id}.json with retries
       │    ├─ ItemStore               SQLite schema, migrations, batched writes
       │    ├─ ItemIngestor            one ingestion cycle
       │    └─ IngestionWorker         BackgroundService that repeats the cycle
       └─ AddHnSqliteFileLogging(...)
            ├─ FileLoggingOptions      + FileLoggingOptionsPathResolver, FileLoggingOptionsValidator
            └─ FileLoggerProvider      channel-backed, rolling, size and retention limits
```

| Type | Responsibility |
| --- | --- |
| `HnSqliteOptions` | Settings bound from the `HnSqlite` configuration section |
| `HnSqlitePaths` | Knows the executable, configuration, data and state folders; resolves relative paths and falls back to the executable folder |
| `HnSqliteOptionsPathResolver` | Post-configures `DatabasePath` into an absolute path |
| `StartupReporter` | Logs the file locations on start and warns about a database left in the working directory |
| `HackerNewsClient` | Typed access to the API, source-generated JSON, retry with back-off |
| `TransientFailurePolicy` | Decides which failures are worth retrying and how long to wait |
| `HackerNewsJsonContext` | `System.Text.Json` source generator context for the API payloads |
| `ItemStore` | Owns the SQLite file: connection settings, migrations, reads and writes |
| `SchemaMigrations` | Ordered list of schema changes keyed by `PRAGMA user_version` |
| `ItemIngestor` | Runs a single cycle: discover, retry, fetch, store |
| `IngestionWorker` | Initializes the database, then runs a cycle on every timer tick |
| `FileLoggerProvider` | Writes log entries to `logs-yyyy-MM-dd.txt` in the log folder in the background |

## The ingestion cycle

`ItemIngestor.RunOnceAsync` performs these steps:

1. **Discover.** Read `maxitem.json` to learn the newest item id.
2. **Find the starting point.** Read the high-water mark from `IngestionState`. If there is
   none, fall back to the highest id in `Items` (this is how 1.x databases resume). If the
   database is empty, start `InitialBackfillCount` items behind the newest item and store
   that starting point immediately.
3. **Retry.** Load up to `BatchSize` ids from `FailedItems` that have been tried fewer than
   `MaxItemAttempts` times and fetch them again.
4. **Fetch new items.** Walk from the high-water mark to the newest item in batches of
   `BatchSize`. Inside a batch, items are requested in parallel, limited by
   `MaxConcurrency`.
5. **Store.** Each batch is written in one transaction that upserts the items, clears
   failures for items that succeeded, records failures for items that did not, and moves
   the high-water mark to the end of the batch.
6. **Report.** One `Information` log line summarises a cycle that did something. Quiet
   cycles log at `Debug`.

Because the high-water mark and the items are committed together, a crash or a stop in the
middle of a cycle never skips items and never loses work that was committed.

### Why failures do not block progress

The API sometimes reports a new `maxitem` before the item itself can be read, and
occasionally returns errors for individual ids. 1.x skipped such items forever. 2.x moves
the high-water mark past them so that the archive keeps up, and records them in
`FailedItems`. Later cycles retry them until they succeed or reach `MaxItemAttempts`.

## Scheduling

`IngestionWorker` uses `PeriodicTimer`. The next cycle starts on the first tick after the
previous cycle finished, so cycles never overlap. A long catch-up simply delays the next
tick. A failed cycle is logged and the worker waits for the next tick.

The 1.x program used `System.Threading.Timer` with an `async` callback. When a cycle took
longer than 30 seconds, for example while catching up after downtime, a second cycle started
on top of the first and both fetched the same ids.

## HTTP

`HackerNewsClient.CreateHttpClient` builds one long-lived `HttpClient` on a
`SocketsHttpHandler` with a five-minute `PooledConnectionLifetime`, so DNS changes are
picked up without the socket exhaustion problems of creating clients per request. The client
is registered as a keyed singleton and disposed by the container on shutdown.

Every request receives the caller's `CancellationToken`. Retries use
`Task.Delay(delay, TimeProvider, CancellationToken)`, so a shutdown interrupts a back-off
wait immediately.

## Storage

`ItemStore` opens a pooled connection per operation. On startup it switches the database to
WAL journal mode, which lets readers (for example `sqlite3` on the command line) query the
archive while HnSqlite writes to it. Each connection uses `synchronous = NORMAL`, the
recommended setting for WAL.

See [database.md](database.md) for the schema.

## Logging

All log messages are defined once with the `LoggerMessage` source generator in
`HnSqlite.Core/Diagnostics/LogMessages.cs`, which avoids boxing and string formatting when a
level is disabled.

The file logger accepts entries on a bounded channel and writes them from a single
background task, so logging never blocks ingestion. When the queue is full new entries are
dropped rather than slowing the service down. Files roll over by day and by size, and the
oldest files beyond `RetainedFileCountLimit` are deleted.

## Cancellation

Every asynchronous method in the library takes a `CancellationToken` and passes it on.
The host's stopping token flows from `IngestionWorker` through `ItemIngestor` into each HTTP
request, each `Parallel.ForEachAsync` loop and each SQLite command.
