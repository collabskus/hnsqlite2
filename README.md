# HnSqlite

HnSqlite is a small, long-running .NET 11 service that follows the public
[Hacker News API](https://github.com/HackerNews/API) and archives every new item
(stories, comments, jobs, polls and poll options) into a local SQLite database.

It is the second generation of [collabskus/hnsqlite](https://github.com/collabskus/hnsqlite),
rewritten for .NET 11 with the generic host, structured logging, cancellation everywhere,
a resumable ingestion pipeline and a test suite that runs against real SQLite files and a
real local HTTP server instead of mocks.

## Highlights

- **Drop-in upgrade.** It reads and upgrades the `hackernews.sqlite` file written by the
  1.x program in place. Existing rows are kept and ingestion resumes after the highest
  stored item.
- **No missed items.** Progress is stored as a high-water mark in the same transaction as
  the items. Items the API cannot return yet are recorded and retried on later cycles.
- **No overlapping cycles.** One cycle at a time, driven by a `PeriodicTimer`, instead of a
  timer that could start a new cycle while the previous one was still catching up.
- **Fast catch-up.** Items are fetched in parallel with a configurable limit and written in
  batches, one transaction per batch, with SQLite in WAL mode.
- **Resilient HTTP.** Timeouts, connection failures, `408`, `429` and `5xx` responses are
  retried with exponential back-off. Other errors are recorded against the item.
- **Bounded logs.** Console logging plus a rolling file log with a size limit per file and
  a retention limit. Per-item messages are `Debug` level, so the default output is one line
  per cycle that did something.
- **Runs as a service.** Works under systemd (including `Type=notify`) and as a Windows
  service without code changes.
- **Graceful shutdown.** `Ctrl+C`, `SIGTERM` and service stop cancel in-flight requests and
  leave the database consistent.

## Quick start

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/collabskus/hnsqlite2.git
cd hnsqlite2
dotnet run --project HnSqlite.Console
```

The first run creates `hackernews.sqlite` in the current directory, starts 100 items behind
the newest item and then checks for new items every 30 seconds. Press `Ctrl+C` to stop.

Prefer a ready-made binary? Every commit to `main` publishes a release with self-contained,
single-file builds for Windows, Linux and macOS. See [docs/releases.md](docs/releases.md).

## Configuration at a glance

Settings come from `appsettings.json` next to the executable, environment variables and
command-line arguments, in that order of increasing priority.

```bash
dotnet run --project HnSqlite.Console -- --HnSqlite:PollInterval=00:01:00 --HnSqlite:DatabasePath=/data/hn.sqlite
```

```bash
export HnSqlite__MaxConcurrency=16
```

| Setting | Default | Meaning |
| --- | --- | --- |
| `HnSqlite:DatabasePath` | `hackernews.sqlite` | SQLite file, relative to the working directory |
| `HnSqlite:PollInterval` | `00:00:30` | Time between cycles |
| `HnSqlite:InitialBackfillCount` | `100` | How far behind the newest item a brand-new database starts |
| `HnSqlite:BatchSize` | `100` | Items per transaction |
| `HnSqlite:MaxConcurrency` | `8` | Parallel item requests |
| `HnSqlite:MaxItemAttempts` | `10` | Attempts per item before it is abandoned |
| `FileLogging:Directory` | `logs` | Folder for the rolling log files |
| `FileLogging:RetainedFileCountLimit` | `14` | Log files kept |
| `FileLogging:FileSizeLimitBytes` | `52428800` | Size at which a log file rolls over |

Every setting, with validation rules, is described in [docs/configuration.md](docs/configuration.md).

## Repository layout

| Path | Contents |
| --- | --- |
| `HnSqlite.Core/` | Library: options, API client, SQLite store, ingestion, file logging, DI registration |
| `HnSqlite.Console/` | The executable: host setup and `appsettings.json` |
| `HnSqlite.Tests/` | xUnit v3 tests on Microsoft Testing Platform |
| `docs/` | Detailed documentation |
| `.github/workflows/` | CI and release pipelines |

## Building and testing

```bash
dotnet build HnSqlite.slnx
dotnet test --solution HnSqlite.slnx
```

The tests need no network access and no external services. See
[docs/testing.md](docs/testing.md).

## Documentation

- [docs/README.md](docs/README.md) – index
- [docs/architecture.md](docs/architecture.md) – how the pieces fit together
- [docs/configuration.md](docs/configuration.md) – every setting
- [docs/database.md](docs/database.md) – schema, migrations and useful queries
- [docs/operations.md](docs/operations.md) – running as a systemd or Windows service
- [docs/upgrading-from-v1.md](docs/upgrading-from-v1.md) – moving an existing 1.x installation
- [docs/testing.md](docs/testing.md) – the test strategy
- [docs/releases.md](docs/releases.md) – CI and release pipelines
- [docs/development.md](docs/development.md) – conventions for contributors
- [docs/troubleshooting.md](docs/troubleshooting.md) – common problems

## License

See [LICENSE.txt](LICENSE.txt).
