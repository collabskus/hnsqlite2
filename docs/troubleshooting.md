# Troubleshooting

## The program stops immediately with `OptionsValidationException`

A setting is invalid. The message names each one, for example
`HnSqlite:BaseAddress must end with '/'.` See [configuration.md](configuration.md).

## HnSqlite started with an empty database

HnSqlite no longer looks in the working directory. Run `hnsqlite --paths` to see which file
it uses, then stop it and move your existing file there, as described in
[Using an existing database](../README.md#using-an-existing-database). The startup log
contains a warning (`StartupReporter[5002]`) when it notices a database with the same name
in the working directory.

## `HnSqlite could not find a writable folder for 'hackernews.sqlite'`

Neither the standard data folder nor the executable folder can be written by the current
user. Set `HnSqlite:DatabasePath` to an absolute path in a writable folder, set
`XDG_DATA_HOME` to a writable folder, or fix the permissions.

## The database is next to the executable instead of in the data folder

The standard folder could not be created or written when HnSqlite first started, or a
database already existed next to the executable. The startup log says so
(`StartupReporter[5001]`). Move the file to the data folder shown by `hnsqlite --paths`
while HnSqlite is stopped; HnSqlite prefers the data folder whenever a database exists there.

## `SQLite Error 5: 'database is locked'`

Another process holds a write lock for longer than the 60-second command timeout. Usually
this is a second copy of HnSqlite, or a long write transaction in a `sqlite3` session. Make
sure only one instance runs against a file. Readers do not block HnSqlite in WAL mode.

## Items appear in `FailedItems`

A few failures are normal: the API sometimes announces a new id a moment before the item
can be read. They are retried on later cycles. If many items fail with the same error,
check network access to `hacker-news.firebaseio.com` and the `LastError` column:

```sql
SELECT LastError, COUNT(*) FROM FailedItems GROUP BY LastError ORDER BY 2 DESC;
```

## The service falls further behind

Look at the `Ingestion cycle finished` lines. If a cycle takes longer than `PollInterval`
and the high-water mark trails the newest item more and more, raise `MaxConcurrency`
moderately (for example to 16) or check the network latency to the API.

## No log files appear

- `FileLogging:Enabled` may be `false`.
- Relative paths are resolved inside the state folder (for example
  `~/.local/state/hnsqlite/logs`), not the working directory. `hnsqlite --paths` shows the
  folder in use.
- The account may lack write permission. The logger then prints
  `HnSqlite could not write to the log file` to standard error and keeps running.

## Log files disappeared

Only the newest `FileLogging:RetainedFileCountLimit` files named `logs-*.txt` are kept in the
log folder. Raise the limit or point `FileLogging:Directory` somewhere else.

## `dotnet test` reports that VSTest is not supported

Use the `--solution` form and keep `global.json` at the repository root:

```bash
dotnet test --solution HnSqlite.slnx
```

## The build fails to start with a native library error on Linux

The SQLite library (`libe_sqlite3.so`, `e_sqlite3.dll` on Windows) ships next to the
executable and must stay in the same folder. Use the archive that matches the machine:
`linux-musl-*` on Alpine, `linux-arm` on 32-bit Raspberry Pi OS. The installer picks the
right one automatically and refuses to switch to a build that does not start.

## The installer reports a rate limit

Anonymous GitHub API calls are limited to 60 per hour per IP address. Set `GITHUB_TOKEN`
or `GH_TOKEN` for the installer, or run it less often.

## The installer says no release has a build for this machine

The installer uses the newest release that has a build for the detected runtime and skips
releases whose builds are still being uploaded. If none of the 20 newest releases has
one, the platform build is failing; check the Actions tab of the repository.

## The installer refuses to install because of a checksum

The download did not match the SHA-256 recorded by GitHub or the published `.sha256`
file. Nothing was changed. Run it again; if it keeps failing, do not work around it and
report the release.
