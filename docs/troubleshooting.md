# Troubleshooting

## The program stops immediately with `OptionsValidationException`

A setting is invalid. The message names each one, for example
`HnSqlite:BaseAddress must end with '/'.` See [configuration.md](configuration.md).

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
- Relative paths are resolved against the working directory. Windows services start in
  `C:\Windows\System32`; use an absolute `FileLogging:Directory`.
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

## The single-file build fails to start with a native library error on Linux

The SQLite library is extracted to the bundle cache on first start. Make sure the service
account can write to `$HOME/.net` or set `DOTNET_BUNDLE_EXTRACT_BASE_DIR` to a writable
folder. On Alpine use the `linux-musl-x64` archive.
