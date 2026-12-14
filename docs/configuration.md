# Configuration

HnSqlite uses the standard .NET configuration system. Sources are applied in this order;
later sources override earlier ones:

1. `appsettings.json` next to the executable
2. `appsettings.{Environment}.json` next to the executable, where the environment comes from
   `DOTNET_ENVIRONMENT`
3. Environment variables
4. Command-line arguments

`appsettings.json` is always read from the executable's folder, so the program finds it
whether it is started with `dotnet run`, from a published folder, or by a service manager.
Relative file paths in settings, such as `DatabasePath` and `FileLogging:Directory`, are
resolved against the **current working directory**. This matches 1.x, which created
`hackernews.sqlite` and `logs/` in the working directory.

## Setting values

| Source | Example |
| --- | --- |
| JSON | `"HnSqlite": { "BatchSize": 200 }` |
| Environment variable | `HnSqlite__BatchSize=200` |
| Command line | `--HnSqlite:BatchSize=200` |

Time spans use the `[d.]hh:mm:ss[.fffffff]` format, for example `00:00:30` for thirty
seconds or `00:00:00.250` for 250 milliseconds.

## `HnSqlite` section

| Setting | Type | Default | Rule |
| --- | --- | --- | --- |
| `BaseAddress` | URI | `https://hacker-news.firebaseio.com/v0/` | Absolute `http` or `https` URI ending in `/` |
| `DatabasePath` | path | `hackernews.sqlite` | Not empty |
| `PollInterval` | time span | `00:00:30` | Greater than zero |
| `InitialBackfillCount` | integer | `100` | Zero or more |
| `BatchSize` | integer | `100` | 1 to 10000 |
| `MaxConcurrency` | integer | `8` | 1 to 64 |
| `MaxItemAttempts` | integer | `10` | 1 or more |
| `MaxRequestRetries` | integer | `3` | 0 to 10 |
| `RetryBaseDelay` | time span | `00:00:01` | Zero or more |
| `RequestTimeout` | time span | `00:00:30` | Greater than zero |

### Details

- **BaseAddress** – Root of the API. The trailing slash matters: request paths such as
  `item/1.json` are resolved relative to it. Point it at a mirror or a local test server if
  needed.
- **DatabasePath** – The SQLite file. Missing folders are created.
- **PollInterval** – Time between the end of one cycle and the start of the next.
- **InitialBackfillCount** – Only used when the database has no progress yet. `0` starts at
  the newest item. A large value backfills history on the first run.
- **BatchSize** – Items per transaction and per high-water mark update. Larger batches
  mean fewer commits; smaller batches mean less repeated work after a crash.
- **MaxConcurrency** – Parallel requests inside a batch. The public API is served by
  Firebase and copes with modest parallelism; keep it reasonable.
- **MaxItemAttempts** – After this many failed cycles an item stays in `FailedItems` and is
  not retried again. See [database.md](database.md) to inspect or reset them.
- **MaxRequestRetries** – Retries per HTTP request for transient failures. The total number
  of attempts is this value plus one.
- **RetryBaseDelay** – First back-off delay. Each further retry doubles it, up to 30 seconds.
- **RequestTimeout** – Timeout for a single HTTP request. Timeouts count as transient.

## `FileLogging` section

| Setting | Type | Default | Rule |
| --- | --- | --- | --- |
| `Enabled` | boolean | `true` | |
| `Directory` | path | `logs` | Not empty |
| `RetainedFileCountLimit` | integer | `14` | 1 or more |
| `FileSizeLimitBytes` | integer | `52428800` (50 MiB) | 1024 or more |
| `QueueCapacity` | integer | `10000` | 1 or more |

Files are named `logs-yyyy-MM-dd.txt` (UTC date), the same names 1.x used. When a file
reaches `FileSizeLimitBytes` the logger continues in `logs-yyyy-MM-dd.1.txt`,
`logs-yyyy-MM-dd.2.txt` and so on. Whenever a new file is opened, the oldest files matching
`logs-*.txt` in the folder are deleted so that at most `RetainedFileCountLimit` remain. With
the defaults the folder never grows beyond roughly 700 MiB.

> **Note:** retention also applies to log files written by 1.x in the same folder. Move
> them elsewhere before the first start if you want to keep them.

## `Logging` section

Log levels use the standard `Logging` section. The file logger's alias is `File`, the
console logger's alias is `Console`.

```json
{
  "Logging": {
    "LogLevel": { "Default": "Information" },
    "File": { "LogLevel": { "Default": "Warning" } }
  }
}
```

Set `HnSqlite.Core` to `Debug` to see each batch and each item that could not be fetched:

```bash
dotnet run --project HnSqlite.Console -- --Logging:LogLevel:HnSqlite.Core=Debug
```

## Validation

Both sections are validated when the host starts. Invalid values stop the program with an
`OptionsValidationException` that names every problem, for example:

```
HnSqlite:BatchSize must be between 1 and 10000.; HnSqlite:BaseAddress must end with '/'.
```
