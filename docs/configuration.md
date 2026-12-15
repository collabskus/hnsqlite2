# Configuration

HnSqlite uses the standard .NET configuration system. Sources are applied in this order;
later sources override earlier ones:

1. `appsettings.json` next to the executable (the shipped defaults; updates replace it)
2. `appsettings.{Environment}.json` next to the executable, where the environment comes from
   `DOTNET_ENVIRONMENT` (default `Production`)
3. `appsettings.json` in the configuration folder (yours; updates never touch it)
4. `appsettings.{Environment}.json` in the configuration folder
5. Environment variables
6. Command-line arguments

Put your own settings in the configuration folder rather than editing the shipped file, so
that installing a new release keeps them. A file there only needs the values you change.

## File locations

HnSqlite never resolves anything against the current working directory. It uses these
folders:

| Folder | Linux and macOS | Windows |
| --- | --- | --- |
| Configuration | `$XDG_CONFIG_HOME/hnsqlite`, default `~/.config/hnsqlite` | `%APPDATA%\hnsqlite` |
| Data (database) | `$XDG_DATA_HOME/hnsqlite`, default `~/.local/share/hnsqlite` | `%LOCALAPPDATA%\hnsqlite` |
| State (logs) | `$XDG_STATE_HOME/hnsqlite`, default `~/.local/state/hnsqlite` | `%LOCALAPPDATA%\hnsqlite` |
| Fallback | the folder that contains the executable | same |

- The `XDG_*` variables are used on every platform, Windows included, when they contain an
  absolute path. Relative or empty values are ignored, as the XDG specification requires.
- The systemd unit shipped with the installer sets `XDG_CONFIG_HOME=/etc` and
  `XDG_DATA_HOME=/var/lib`, which gives `/etc/hnsqlite` and `/var/lib/hnsqlite`, and sets
  `FileLogging__Directory=/var/log/hnsqlite`.

How `HnSqlite:DatabasePath` is resolved:

1. An absolute path, or a path starting with `~/`, is used as it is.
2. Otherwise, if the file already exists in the data folder, that file is used.
3. Otherwise, if it already exists in the executable folder, that file is used.
4. Otherwise the data folder is created (mode `0700` on Linux and macOS) and checked by
   writing and deleting a probe file. If that works, the database is created there.
5. Otherwise the executable folder is checked the same way and used.
6. If neither is writable, the program stops with a message that names both folders.

`FileLogging:Directory` follows steps 1, 4 and 5 with the state folder; if nothing is
writable, file logging reports the problem on standard error and the program keeps running.

`HnSqlite.Console --paths` prints the result of all of this for the current user and
configuration, and the first log line of every run repeats the database location.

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
- **DatabasePath** – The SQLite file. Relative paths are resolved inside the data folder as
  described in [File locations](#file-locations). Missing folders are created.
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
| `Directory` | path | `logs`, inside the state folder | Not empty |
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
hnsqlite --Logging:LogLevel:HnSqlite.Core=Debug
```

## Validation

Both sections are validated when the host starts. Invalid values stop the program with an
`OptionsValidationException` that names every problem, for example:

```
HnSqlite:BatchSize must be between 1 and 10000.; HnSqlite:BaseAddress must end with '/'.
```
