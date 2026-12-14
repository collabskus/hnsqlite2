# Operations

## Choosing a build

| Option | When to use it |
| --- | --- |
| Release archive | Production. Self-contained single file, no .NET installation needed. |
| `dotnet publish` | You want to build it yourself for a specific runtime. |
| `dotnet run` | Development, or a machine that already has the .NET 11 SDK. |

Release archives are named `hnsqlite-<version>-<runtime>.zip` (Windows) or
`.tar.gz` (Linux and macOS) and contain:

- `HnSqlite.Console` (`HnSqlite.Console.exe` on Windows)
- `appsettings.json`

Build one yourself:

```bash
dotnet publish HnSqlite.Console/HnSqlite.Console.csproj -c Release -r linux-x64 \
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o ./publish/linux-x64
```

The SQLite native library is bundled inside the single file and extracted on first start
into the .NET bundle cache. Set `DOTNET_BUNDLE_EXTRACT_BASE_DIR` if the service account
cannot write to its home folder.

## Linux with systemd

Example layout:

| Path | Purpose |
| --- | --- |
| `/opt/hnsqlite/` | Unpacked release archive |
| `/var/lib/hnsqlite/` | Working directory: database and `logs/` |

```bash
sudo useradd --system --home /var/lib/hnsqlite --create-home hnsqlite
sudo mkdir -p /opt/hnsqlite
sudo tar -xzf hnsqlite-2.0.N-linux-x64.tar.gz -C /opt/hnsqlite
sudo chmod +x /opt/hnsqlite/HnSqlite.Console
```

`/etc/systemd/system/hnsqlite.service`:

```ini
[Unit]
Description=HnSqlite Hacker News archiver
Wants=network-online.target
After=network-online.target

[Service]
Type=notify
User=hnsqlite
WorkingDirectory=/var/lib/hnsqlite
ExecStart=/opt/hnsqlite/HnSqlite.Console
Restart=on-failure
RestartSec=10
TimeoutStopSec=30
Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR=/var/lib/hnsqlite/.bundle
NoNewPrivileges=true
ProtectSystem=strict
ReadWritePaths=/var/lib/hnsqlite
PrivateTmp=true

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now hnsqlite
journalctl -u hnsqlite -f
```

`Type=notify` works because the host calls `AddSystemd()`: it reports readiness and
stopping to systemd and switches console output to the journal format. Because journald
already keeps the console output, you can disable the file log on such machines:

```ini
Environment=FileLogging__Enabled=false
```

### Running from source with `dotnet run`

If a unit currently runs `dotnet run` inside `HnSqlite.Console/`, it keeps working: the
working directory is still the project folder, so `hackernews.sqlite` and `logs/` are found
where they were. Running a published build is recommended, though: `dotnet run` builds on
every start, keeps the SDK and MSBuild in memory and uses more RAM on small servers.

## Windows service

```powershell
Expand-Archive hnsqlite-2.0.N-win-x64.zip C:\Services\HnSqlite
New-Item -ItemType Directory C:\ProgramData\HnSqlite
sc.exe create HnSqlite binPath= "C:\Services\HnSqlite\HnSqlite.Console.exe --HnSqlite:DatabasePath=C:\ProgramData\HnSqlite\hackernews.sqlite --FileLogging:Directory=C:\ProgramData\HnSqlite\logs" start= delayed-auto
sc.exe start HnSqlite
```

Windows services start in `C:\Windows\System32`, so always give absolute paths for the
database and the log folder, as above. `AddWindowsService()` makes the host report its
status to the Service Control Manager.

## macOS

Run the binary from a terminal, or create a `launchd` agent whose `WorkingDirectory` is the
folder that should hold the database. Releases built for macOS are not notarised; remove the
quarantine attribute after downloading:

```bash
xattr -d com.apple.quarantine ./HnSqlite.Console
```

## Disk usage

- The archive grows by roughly one gigabyte per few million items, depending on comment
  length.
- With default settings the `logs` folder stays below about 700 MiB.
- WAL files are checkpointed automatically and normally stay small.

Check free space before raising `InitialBackfillCount` to backfill history.

## Backups

Stop the service, or use SQLite's online backup, which is safe while HnSqlite writes:

```bash
sqlite3 /var/lib/hnsqlite/hackernews.sqlite ".backup '/backups/hackernews-$(date +%F).sqlite'"
```

## Health checks

The service is healthy when the high-water mark keeps moving:

```bash
sqlite3 /var/lib/hnsqlite/hackernews.sqlite "SELECT Value FROM IngestionState WHERE Key = 'HighWaterMark';"
```

The log contains one `Ingestion cycle finished` line per cycle that stored items, including
the elapsed time and how far behind the newest item it is.
