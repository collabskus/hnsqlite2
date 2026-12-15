# HnSqlite

HnSqlite is a small, long-running .NET 11 service that follows the public
[Hacker News API](https://github.com/HackerNews/API) and archives every new item
(stories, comments, jobs, polls and poll options) into a local SQLite database.

It is the second generation of [collabskus/hnsqlite](https://github.com/collabskus/hnsqlite),
rewritten for .NET 11 with the generic host, structured logging, cancellation everywhere,
a resumable ingestion pipeline and a test suite that runs against real SQLite files and a
real local HTTP server instead of mocks.

## Highlights

- **No .NET installation needed.** Every release ships self-contained builds for Linux
  (x64, ARM64, ARM32, Alpine), Windows and macOS.
- **Predictable file locations.** Configuration, the database and logs live in the
  [XDG base directories](https://specifications.freedesktop.org/basedir-spec/latest/)
  (or the Windows equivalents), never in whatever folder the program was started from.
  If those folders are not writable, HnSqlite uses the folder that holds the executable.
- **Unattended updates.** Linux releases include `install-hnsqlite.sh`, which installs or
  updates HnSqlite from GitHub releases, verifies SHA-256 checksums, switches versions
  atomically and is safe to run from cron.
- **Drop-in upgrade.** It reads and upgrades the `hackernews.sqlite` file written by the
  1.x program in place. Existing rows are kept and ingestion resumes after the highest
  stored item.
- **No missed items.** Progress is stored as a high-water mark in the same transaction as
  the items. Items the API cannot return yet are recorded and retried on later cycles.
- **Fast catch-up.** Items are fetched in parallel with a configurable limit and written in
  batches, one transaction per batch, with SQLite in WAL mode.
- **Resilient HTTP.** Timeouts, connection failures, `408`, `429` and `5xx` responses are
  retried with exponential back-off. Other errors are recorded against the item.
- **Bounded logs.** Console logging plus a rolling file log with a size limit per file and
  a retention limit.
- **Runs as a service.** Works under systemd (`Type=notify`, hardened unit included) and as
  a Windows service without code changes.

## Contents

- [Install on Debian 13 (trixie)](#install-on-debian-13-trixie)
- [Where HnSqlite keeps its files](#where-hnsqlite-keeps-its-files)
- [Using an existing database](#using-an-existing-database)
- [Configuration at a glance](#configuration-at-a-glance)
- [Other platforms](#other-platforms)
- [Building from source](#building-from-source)
- [Documentation](#documentation)

## Install on Debian 13 (trixie)

These steps assume a fresh Debian 13 machine **without** the .NET SDK or runtime. The
release builds are self-contained: the .NET runtime and the SQLite library are inside the
archive, so nothing from Microsoft has to be installed. They work the same way on Debian 12,
Ubuntu 22.04 or newer and Raspberry Pi OS.

### 1. Install the tools the installer needs

```bash
sudo apt-get update
sudo apt-get install --yes curl jq ca-certificates sqlite3
```

`sqlite3` is optional; it is only used to look inside the database. `tar`, `gzip`,
`sha256sum`, `flock` and `timeout` are part of every Debian installation.

### 2. Download and check the installer

```bash
cd /tmp
curl -fsSLO https://github.com/collabskus/hnsqlite2/releases/latest/download/install-hnsqlite.sh
curl -fsSLO https://github.com/collabskus/hnsqlite2/releases/latest/download/install-hnsqlite.sh.sha256
sha256sum --check install-hnsqlite.sh.sha256
less install-hnsqlite.sh
```

Reading a script before running it as root is good practice; this one is plain Bash
without any downloaded code of its own.

### 3. Install HnSqlite as a system service

```bash
sudo bash install-hnsqlite.sh --install-service
```

The installer:

1. detects the CPU architecture and C library (`linux-x64`, `linux-arm64`, `linux-arm`,
   `linux-musl-x64`, `linux-musl-arm64`);
2. finds the newest release that has a build for this machine;
3. downloads it and checks its SHA-256 against the digest GitHub recorded on upload and
   against the published `.sha256` file, and refuses to continue if neither matches;
4. rejects archives containing links or unexpected paths, unpacks into a staging folder
   and runs `HnSqlite.Console --version` to make sure the build starts on this machine;
5. moves the release to `/opt/hnsqlite/releases/<version>` and atomically points
   `/opt/hnsqlite/current` at it;
6. links `/usr/local/bin/hnsqlite` to the current executable;
7. with `--install-service`: creates the `hnsqlite` system user, installs
   `/etc/systemd/system/hnsqlite.service`, enables and starts it.

| Path | Contents | Owner |
| --- | --- | --- |
| `/opt/hnsqlite/releases/<version>/` | Executable, `libe_sqlite3.so`, default `appsettings.json`, installer, unit file | root, read-only for the service |
| `/opt/hnsqlite/current` | Link to the active release | root |
| `/usr/local/bin/hnsqlite` | Link to `/opt/hnsqlite/current/HnSqlite.Console` | root |
| `/etc/hnsqlite/` | Your configuration, `appsettings.json` (optional) | root |
| `/var/lib/hnsqlite/hackernews.sqlite` | The archive | `hnsqlite` |
| `/var/log/hnsqlite/` | Rolling log files | `hnsqlite` |

### 4. Check that it runs

```bash
systemctl status hnsqlite
journalctl -u hnsqlite -f
```

The first lines show where everything lives:

```
info: HnSqlite.Core.Diagnostics.StartupReporter[5000] Application folder /opt/hnsqlite/releases/2.0.57; user configuration /etc/hnsqlite/appsettings.json (exists: False); database /var/lib/hnsqlite/hackernews.sqlite (Standard)
info: HnSqlite.Core.Storage.ItemStore[2001] Database ready at /var/lib/hnsqlite/hackernews.sqlite with schema version 2; high-water mark ...
```

A new database starts 100 items behind the newest item and then checks for new items
every 30 seconds.

### 5. Keep it updated automatically

The installer is part of every Linux release and is installed next to the executable, so
each update also updates the installer. Schedule it with cron:

```bash
sudo tee /etc/cron.d/hnsqlite-update > /dev/null <<'EOF'
SHELL=/bin/bash
PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
17 */6 * * * root /opt/hnsqlite/current/install-hnsqlite.sh --quiet 2>&1 | logger -t hnsqlite-update
EOF
```

Every six hours it checks GitHub. When nothing changed it does nothing. When a new release
exists it installs it, restarts `hnsqlite.service` and keeps the three newest releases
for rollback. Concurrent runs are prevented with a lock. See what it did with
`journalctl -t hnsqlite-update`. Without `| logger ...`, cron mails the output instead,
and `--quiet` keeps that mail to updates and errors.

Anonymous GitHub API requests are limited to 60 per hour per IP address, which is plenty
for this schedule. If many machines share one address, give the script a token with no
scopes (or a fine-grained token with read-only access to public repositories). It reads
`GITHUB_TOKEN`, then `GH_TOKEN`, and works without either:

```bash
sudo tee /etc/cron.d/hnsqlite-update > /dev/null <<'EOF'
SHELL=/bin/bash
PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
GITHUB_TOKEN=github_pat_replace_me
17 */6 * * * root /opt/hnsqlite/current/install-hnsqlite.sh --quiet 2>&1 | logger -t hnsqlite-update
EOF
sudo chmod 600 /etc/cron.d/hnsqlite-update
```

The token is only sent to the GitHub API, never put on a command line (where other users
could read it with `ps`), and if GitHub rejects it the installer continues anonymously.

Other installer commands:

```bash
sudo /opt/hnsqlite/current/install-hnsqlite.sh --check              # is an update available?
sudo /opt/hnsqlite/current/install-hnsqlite.sh --version v2.0.50 --force   # roll back
/opt/hnsqlite/current/install-hnsqlite.sh --help
```

### 6. Configure (optional)

Defaults work without any configuration. To change a setting, create
`/etc/hnsqlite/appsettings.json` with only the values you want to change:

```bash
sudo tee /etc/hnsqlite/appsettings.json > /dev/null <<'EOF'
{
  "HnSqlite": {
    "PollInterval": "00:01:00",
    "MaxConcurrency": 16
  }
}
EOF
sudo systemctl restart hnsqlite
```

Updates never touch `/etc/hnsqlite` or `/var/lib/hnsqlite`. To change the unit itself,
use a drop-in (`sudo systemctl edit hnsqlite`) instead of editing the installed file,
because `--install-service` rewrites it.

### Uninstall

```bash
sudo systemctl disable --now hnsqlite
sudo rm -f /etc/systemd/system/hnsqlite.service /etc/cron.d/hnsqlite-update /usr/local/bin/hnsqlite
sudo systemctl daemon-reload
sudo rm -rf /opt/hnsqlite
```

The archive in `/var/lib/hnsqlite`, the logs in `/var/log/hnsqlite`, the configuration in
`/etc/hnsqlite` and the `hnsqlite` user are left in place; remove them yourself if you no
longer need them (`sudo userdel hnsqlite`).

### Install for one user instead of as a service

Run the installer without `sudo`:

```bash
bash install-hnsqlite.sh
~/.local/bin/hnsqlite
```

It installs into `~/.local/opt/hnsqlite` and links `~/.local/bin/hnsqlite`. The database
goes to `~/.local/share/hnsqlite/hackernews.sqlite`. Keep it updated from your own crontab
(`crontab -e`):

```
17 */6 * * * $HOME/.local/opt/hnsqlite/current/install-hnsqlite.sh --quiet
```

If a `systemctl --user` unit named `hnsqlite.service` is running, the installer restarts
it after an update.

## Where HnSqlite keeps its files

HnSqlite never uses the current working directory. Every file has a fixed default
location:

| File | Linux and macOS | Windows | systemd service from the installer |
| --- | --- | --- | --- |
| Configuration | `$XDG_CONFIG_HOME/hnsqlite/appsettings.json`, default `~/.config/hnsqlite/appsettings.json` | `%APPDATA%\hnsqlite\appsettings.json` | `/etc/hnsqlite/appsettings.json` |
| Database | `$XDG_DATA_HOME/hnsqlite/hackernews.sqlite`, default `~/.local/share/hnsqlite/hackernews.sqlite` | `%LOCALAPPDATA%\hnsqlite\hackernews.sqlite` | `/var/lib/hnsqlite/hackernews.sqlite` |
| Logs | `$XDG_STATE_HOME/hnsqlite/logs/`, default `~/.local/state/hnsqlite/logs/` | `%LOCALAPPDATA%\hnsqlite\logs\` | `/var/log/hnsqlite/` and the journal |
| Default settings | `appsettings.json` next to the executable | same | `/opt/hnsqlite/current/appsettings.json` |

The rules:

- `XDG_CONFIG_HOME`, `XDG_DATA_HOME` and `XDG_STATE_HOME` are honoured on every platform
  when they hold an absolute path; relative values are ignored, as the specification
  requires.
- `HnSqlite:DatabasePath` and `FileLogging:Directory` may be relative (resolved inside the
  folders above), absolute (used as they are) or start with `~/` (your home folder).
- Before creating a database, HnSqlite looks for an existing one, first in the standard
  data folder and then next to the executable, and uses the first it finds. Otherwise it
  creates the database in the standard data folder, or next to the executable if the
  standard folder cannot be created or written. Logs follow the same fallback.
- Folders HnSqlite creates are private to the user (`0700` on Linux and macOS).
- If a database with the same name is lying in the working directory, HnSqlite logs a
  warning with the path it uses instead, because earlier 2.0 builds stored it there.

To see the exact paths on a machine, run:

```bash
hnsqlite --paths
```

```
Executable folder:  /home/kushal/.local/opt/hnsqlite/releases/2.0.57
Working directory:  /home/kushal (not used for any file)

Configuration files, later files override earlier ones:
  /home/kushal/.local/opt/hnsqlite/releases/2.0.57/appsettings.json [found]
  /home/kushal/.local/opt/hnsqlite/releases/2.0.57/appsettings.Production.json [not present]
  /home/kushal/.config/hnsqlite/appsettings.json [not present]
  /home/kushal/.config/hnsqlite/appsettings.Production.json [not present]
  then environment variables, then command-line arguments

Database:    /home/kushal/.local/share/hnsqlite/hackernews.sqlite
             standard per-user folder (XDG base directory); the file will be created on first start

Log folder:  /home/kushal/.local/state/hnsqlite/logs
             standard per-user folder (XDG base directory)
```

`--paths` accepts the same overrides as a normal run, for example
`hnsqlite --paths --HnSqlite:DatabasePath=/srv/hn.sqlite`. For the systemd service, the
paths are fixed by the unit file and shown in the table above.

## Using an existing database

You can keep an archive you already have, from 1.x or from an earlier 2.0 build. Put it
where HnSqlite looks **before the first start**, or at any time while HnSqlite is stopped.

1. Find the target path with `hnsqlite --paths` (or use the table above).
2. Stop HnSqlite.
3. Copy the file there under the name `hackernews.sqlite`. If the old program is still
   running or did not shut down cleanly, copy it with SQLite's backup command instead of
   `cp`, so that no `-wal` content is lost: `sqlite3 old.sqlite ".backup 'new.sqlite'"`.
4. Start HnSqlite. The log shows `Database ready at <path> ... high-water mark <id>` and
   ingestion continues after that id. A 1.x file is upgraded in place first; see
   [docs/upgrading-from-v1.md](docs/upgrading-from-v1.md).

On the Debian service installed above:

```bash
sudo systemctl stop hnsqlite
sudo rm -f /var/lib/hnsqlite/hackernews.sqlite /var/lib/hnsqlite/hackernews.sqlite-wal /var/lib/hnsqlite/hackernews.sqlite-shm
sudo sqlite3 /path/to/old/hackernews.sqlite ".backup '/var/lib/hnsqlite/hackernews.sqlite'"
sudo chown hnsqlite:hnsqlite /var/lib/hnsqlite/hackernews.sqlite
sudo chmod 0640 /var/lib/hnsqlite/hackernews.sqlite
sudo systemctl start hnsqlite
```

The `rm` line deletes the database the service created on its first start, if it already
ran; skip it if `/var/lib/hnsqlite` holds data you want to keep. Removing that database's
`-wal` and `-shm` files matters, because SQLite would otherwise try to apply them to the
file you copied in. The backup command writes a complete, self-contained file even while
the old database is in use.

On Windows, for a database created by `dotnet run` in the project folder:

```powershell
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\hnsqlite" | Out-Null
Move-Item .\HnSqlite.Console\hackernews.sqlite* "$env:LOCALAPPDATA\hnsqlite\"
```

Alternatively, leave the file where it is and point HnSqlite at it with an absolute
`HnSqlite:DatabasePath`.

## Configuration at a glance

Settings are layered; later sources win:

1. `appsettings.json` next to the executable (shipped defaults, replaced by updates)
2. `appsettings.json` in the configuration folder (yours, never touched by updates)
3. Environment variables, for example `HnSqlite__MaxConcurrency=16`
4. Command-line arguments, for example `--HnSqlite:PollInterval=00:01:00`

| Setting | Default | Meaning |
| --- | --- | --- |
| `HnSqlite:DatabasePath` | `hackernews.sqlite` | SQLite file; relative paths are inside the data folder |
| `HnSqlite:PollInterval` | `00:00:30` | Time between cycles |
| `HnSqlite:InitialBackfillCount` | `100` | How far behind the newest item a brand-new database starts |
| `HnSqlite:BatchSize` | `100` | Items per transaction |
| `HnSqlite:MaxConcurrency` | `8` | Parallel item requests |
| `HnSqlite:MaxItemAttempts` | `10` | Attempts per item before it is abandoned |
| `FileLogging:Enabled` | `true` | Write rolling log files |
| `FileLogging:Directory` | `logs` | Log folder; relative paths are inside the state folder |
| `FileLogging:RetainedFileCountLimit` | `14` | Log files kept |
| `FileLogging:FileSizeLimitBytes` | `52428800` | Size at which a log file rolls over |

Every setting, with validation rules, is described in [docs/configuration.md](docs/configuration.md).

Command-line switches:

| Switch | Effect |
| --- | --- |
| `--paths` | Print where configuration, the database and logs are, then exit |
| `--version` | Print the version, then exit |
| `--help` | Print usage, then exit |

## Other platforms

Every commit to `main` publishes a release with self-contained builds; see
[docs/releases.md](docs/releases.md) for the list of archives.

- **Other Linux distributions:** the installer works on any systemd or non-systemd
  distribution with Bash, curl and jq, including Alpine (`linux-musl-*`).
- **Windows:** unpack `hnsqlite-<version>-win-x64.zip` anywhere and run
  `HnSqlite.Console.exe`. Running it as a Windows service is described in
  [docs/operations.md](docs/operations.md).
- **macOS:** unpack the `osx-arm64` or `osx-x64` archive. macOS builds are best effort; a
  failing or delayed macOS build never blocks a release.

Each archive has a `.sha256` file next to it and a signed build provenance attestation.
Check an archive you downloaded by hand with
`sha256sum --check hnsqlite-<version>-<runtime>.tar.gz.sha256`, or, with the GitHub CLI,
`gh attestation verify hnsqlite-<version>-<runtime>.tar.gz --repo collabskus/hnsqlite2`.

## Building from source

Building needs the [.NET 11 SDK](https://dotnet.microsoft.com/download); running a release
build does not.

```bash
git clone https://github.com/collabskus/hnsqlite2.git
cd hnsqlite2
dotnet build HnSqlite.slnx
dotnet test --solution HnSqlite.slnx
dotnet run --project HnSqlite.Console
dotnet run --project HnSqlite.Console -- --paths
```

`dotnet run` uses the same standard folders as a release build. The tests need no network
access and no external services. See [docs/development.md](docs/development.md) and
[docs/testing.md](docs/testing.md).

## Repository layout

| Path | Contents |
| --- | --- |
| `HnSqlite.Core/` | Library: options, paths, API client, SQLite store, ingestion, file logging, DI registration |
| `HnSqlite.Console/` | The executable: host setup, `--paths`, `--version` and `appsettings.json` |
| `HnSqlite.Tests/` | xUnit v3 tests on Microsoft Testing Platform |
| `packaging/linux/` | `install-hnsqlite.sh` and the systemd unit shipped in Linux releases |
| `docs/` | Detailed documentation |
| `.github/` | CI, release, security audit and Dependabot configuration |

## Documentation

- [docs/README.md](docs/README.md) – index
- [docs/architecture.md](docs/architecture.md) – how the pieces fit together
- [docs/configuration.md](docs/configuration.md) – every setting and how paths are resolved
- [docs/database.md](docs/database.md) – schema, migrations and useful queries
- [docs/operations.md](docs/operations.md) – the installer, systemd, Windows service, backups
- [docs/upgrading-from-v1.md](docs/upgrading-from-v1.md) – moving an existing 1.x installation
- [docs/testing.md](docs/testing.md) – the test strategy
- [docs/releases.md](docs/releases.md) – CI, releases, dependency and SDK updates
- [docs/development.md](docs/development.md) – conventions for contributors
- [docs/troubleshooting.md](docs/troubleshooting.md) – common problems

## License

See [LICENSE.txt](LICENSE.txt).
