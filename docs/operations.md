# Operations

## Choosing a build

| Option | When to use it |
| --- | --- |
| `install-hnsqlite.sh` | Linux. Installs, updates and optionally sets up the systemd service. |
| Release archive | Any platform. Self-contained, no .NET installation needed. |
| `dotnet publish` | You want to build it yourself for a specific runtime. |
| `dotnet run` | Development, or a machine that already has the .NET 11 SDK. |

Release archives are named `hnsqlite-<version>-<runtime>.zip` (Windows) or
`.tar.gz` (Linux and macOS) and contain:

| File | Purpose |
| --- | --- |
| `HnSqlite.Console` (`HnSqlite.Console.exe` on Windows) | Self-contained single-file executable with embedded debug symbols |
| `libe_sqlite3.so` / `e_sqlite3.dll` / `libe_sqlite3.dylib` | Native SQLite library; must stay next to the executable |
| `appsettings.json` | Default settings |
| `install-hnsqlite.sh` | Linux only: installer and updater |
| `hnsqlite.service` | Linux only: hardened systemd unit |

The native SQLite library is shipped next to the executable rather than extracted at run
time, so the program never needs a writable bundle cache in the home folder. This matters
for hardened services with `ProtectSystem=strict` or read-only home folders.

Build one yourself:

```bash
dotnet publish HnSqlite.Console/HnSqlite.Console.csproj -c Release -r linux-x64 \
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false \
  -o ./publish/linux-x64
```

## The Linux installer

`install-hnsqlite.sh` installs into a versioned layout:

```
/opt/hnsqlite/
  releases/
    2.0.55/
    2.0.56/
    2.0.57/     HnSqlite.Console, libe_sqlite3.so, appsettings.json,
                install-hnsqlite.sh, hnsqlite.service, VERSION
  current -> releases/2.0.57
  .install.lock
/usr/local/bin/hnsqlite -> /opt/hnsqlite/current/HnSqlite.Console
```

Run as a regular user, the defaults are `~/.local/opt/hnsqlite` and `~/.local/bin`.

### What a run does

1. Takes an exclusive lock (`flock`) on `.install.lock`; a second concurrent run exits
   quietly with status 0.
2. Detects the runtime from `uname -m`, the word size and the C library (glibc or musl).
3. Reads the 20 newest releases from the GitHub API and picks the newest full release that
   has an archive for this runtime, so a release whose builds are still uploading is
   skipped instead of failing. With `--version` it reads exactly that release.
4. Does nothing if that version is installed (or if a newer one is installed, so a deleted
   release never causes a downgrade). `--force` reinstalls.
5. Downloads the archive through the API with retries and timeouts, HTTPS only.
6. Verifies SHA-256 against the digest GitHub recorded on upload and against
   `<archive>.sha256`; at least one must exist and every one that exists must match.
7. Lists the archive and rejects links, devices, absolute paths and `..`.
8. Unpacks into `releases/.staging-*`, fixes permissions, writes `VERSION` and runs
   `HnSqlite.Console --version`. A build that does not start is never activated.
9. Renames the staging folder to `releases/<version>` and replaces the `current` link
   atomically (`mv -T`), then updates the command link.
10. Restarts `hnsqlite.service` if it is active (`systemctl --user` for non-root installs),
    unless `--no-restart` is given.
11. Keeps the newest `--keep` releases (default 3, minimum 2) and deletes older ones,
    never the active one.

Because each release contains its own copy of the installer, the cron job that runs
`/opt/hnsqlite/current/install-hnsqlite.sh` always runs the installer of the active
release, and an update replaces the installer as well. The running copy is never modified
in place, so Bash can finish reading it safely.

### Options and environment

| Option | Meaning |
| --- | --- |
| `--prefix DIR` | Installation folder |
| `--bin-dir DIR` | Folder for the `hnsqlite` link |
| `--version TAG` | Install a specific release, for example `v2.0.57` |
| `--keep N` | Releases to keep |
| `--install-service` | Root only: create the `hnsqlite` user, install, enable and start the unit |
| `--no-restart` | Do not restart a running service after an update |
| `--check` | Only report whether an update is available |
| `--force` | Reinstall or downgrade |
| `-q`, `--quiet` | Print only changes and errors |

| Variable | Meaning |
| --- | --- |
| `GITHUB_TOKEN`, then `GH_TOKEN` | Optional token for API calls. Sent in a header read from a private temporary file, never on the command line. If GitHub rejects it, the run continues anonymously. |
| `HNSQLITE_REPO` | Repository to install from |
| `HNSQLITE_PREFIX`, `HNSQLITE_BIN_DIR`, `HNSQLITE_SERVICE` | Defaults for the matching options and the service name |

Exit status is `0` when the installation is up to date afterwards (including "nothing to
do" and "another run holds the lock") and `1` on any error, in which case the previously
active release keeps running untouched.

### Scheduling updates

With cron, see the [README](../README.md#5-keep-it-updated-automatically). With a systemd
timer instead:

```ini
# /etc/systemd/system/hnsqlite-update.service
[Unit]
Description=Update HnSqlite from GitHub releases
Wants=network-online.target
After=network-online.target

[Service]
Type=oneshot
ExecStart=/opt/hnsqlite/current/install-hnsqlite.sh --quiet
```

```ini
# /etc/systemd/system/hnsqlite-update.timer
[Unit]
Description=Check for HnSqlite updates every six hours

[Timer]
OnBootSec=15min
OnUnitActiveSec=6h
RandomizedDelaySec=30min
Persistent=true

[Install]
WantedBy=timers.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now hnsqlite-update.timer
```

## Linux with systemd

`sudo bash install-hnsqlite.sh --install-service` sets everything up. The unit it installs,
`hnsqlite.service`, looks like this (abridged):

```ini
[Service]
Type=notify
User=hnsqlite
Group=hnsqlite
ExecStart=/opt/hnsqlite/current/HnSqlite.Console
Environment=XDG_CONFIG_HOME=/etc
Environment=XDG_DATA_HOME=/var/lib
Environment=FileLogging__Directory=/var/log/hnsqlite
ConfigurationDirectory=hnsqlite
StateDirectory=hnsqlite
LogsDirectory=hnsqlite
WorkingDirectory=/var/lib/hnsqlite
Restart=on-failure
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
PrivateDevices=true
RestrictAddressFamilies=AF_UNIX AF_INET AF_INET6
CapabilityBoundingSet=
```

- systemd creates `/etc/hnsqlite`, `/var/lib/hnsqlite` and `/var/log/hnsqlite` with the right
  owners. The XDG variables make HnSqlite use exactly those folders.
- The service user owns only its data and logs; the program files in `/opt/hnsqlite` belong
  to root and cannot be modified by the service.
- `Type=notify` works because the host calls `AddSystemd()`: it reports readiness and
  stopping to systemd and switches console output to the journal format.
- The process exits with status 1 when it cannot start or the worker fails, so
  `Restart=on-failure` restarts it.
- `MemoryDenyWriteExecute` is deliberately not set: the .NET JIT needs writable and
  executable memory.

Change settings through `/etc/hnsqlite/appsettings.json`, and the unit through a drop-in:

```bash
sudo systemctl edit hnsqlite
```

```ini
[Service]
Environment=FileLogging__Enabled=false
```

Disabling the file log is reasonable here because journald already keeps the console
output (`journalctl -u hnsqlite`).

### Running from source with `dotnet run`

`dotnet run` uses the same standard folders as a release build, so a unit that runs
`dotnet run` now finds the database in `~/.local/share/hnsqlite/` of its user rather than
in the project folder. Move the file there, or pass an absolute
`--HnSqlite:DatabasePath`. Running a published build is recommended: `dotnet run` builds
on every start, keeps the SDK and MSBuild in memory and uses more RAM on small servers.

## Windows service

```powershell
Expand-Archive hnsqlite-2.0.N-win-x64.zip C:\Services\HnSqlite
New-Item -ItemType Directory C:\ProgramData\HnSqlite
sc.exe create HnSqlite binPath= "C:\Services\HnSqlite\HnSqlite.Console.exe --HnSqlite:DatabasePath=C:\ProgramData\HnSqlite\hackernews.sqlite --FileLogging:Directory=C:\ProgramData\HnSqlite\logs" start= delayed-auto
sc.exe start HnSqlite
```

A service running as `LocalSystem` has its own profile, so the default
`%LOCALAPPDATA%\hnsqlite` would point into
`C:\Windows\System32\config\systemprofile\AppData\Local`. Give absolute paths, as above,
so the files are easy to find. `AddWindowsService()` makes the host report its status to
the Service Control Manager.

For an interactive user, the defaults are `%APPDATA%\hnsqlite\appsettings.json`,
`%LOCALAPPDATA%\hnsqlite\hackernews.sqlite` and `%LOCALAPPDATA%\hnsqlite\logs`.

## macOS

Run the binary from a terminal, or create a `launchd` agent. HnSqlite uses the XDG folders
on macOS too (`~/.config/hnsqlite`, `~/.local/share/hnsqlite`, `~/.local/state/hnsqlite`).
Releases built for macOS are not notarised; remove the quarantine attribute after
downloading:

```bash
xattr -dr com.apple.quarantine ./hnsqlite-2.0.N-osx-arm64
```

## Disk usage

- The archive grows by roughly one gigabyte per few million items, depending on comment
  length.
- With default settings the log folder stays below about 700 MiB.
- WAL files are checkpointed automatically and normally stay small.
- The installer keeps three releases; each is a self-contained build of several tens of megabytes.

Check free space before raising `InitialBackfillCount` to backfill history.

## Backups

Use SQLite's online backup, which is safe while HnSqlite writes:

```bash
sudo sqlite3 /var/lib/hnsqlite/hackernews.sqlite ".backup '/backups/hackernews-$(date +%F).sqlite'"
```

## Health checks

The service is healthy when the high-water mark keeps moving:

```bash
sudo sqlite3 /var/lib/hnsqlite/hackernews.sqlite "SELECT Value FROM IngestionState WHERE Key = 'HighWaterMark';"
```

The log contains one `Ingestion cycle finished` line per cycle that stored items, including
the elapsed time and how far behind the newest item it is.
