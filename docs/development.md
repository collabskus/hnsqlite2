# Development

## Prerequisites

- .NET 11 SDK (`global.json` pins `11.0.100` and rolls forward to the latest 11.0 feature band)
- Any editor: Visual Studio 2026, Rider or VS Code with C# Dev Kit

## Everyday commands

```bash
dotnet restore HnSqlite.slnx
dotnet build HnSqlite.slnx
dotnet test --solution HnSqlite.slnx
dotnet run --project HnSqlite.Console
```

## Solution layout

| Project | Kind | References |
| --- | --- | --- |
| `HnSqlite.Core` | Class library | `Microsoft.Data.Sqlite`, `Microsoft.Extensions.*` |
| `HnSqlite.Console` | Executable | `HnSqlite.Core`, `Microsoft.Extensions.Hosting` with systemd and Windows service support |
| `HnSqlite.Tests` | xUnit v3 executable | `HnSqlite.Core`, `Microsoft.AspNetCore.App` (for the local test server) |

Shared MSBuild settings are in `Directory.Build.props`. Package versions are managed
centrally in `Directory.Packages.props`; project files list packages without versions.

## Code conventions

- **No inline comments.** Code is written to explain itself through names and small
  methods. Explanations belong in this `docs/` folder or in commit messages. This applies
  to C#, project files and workflow files.
- **Cancellation everywhere.** Every asynchronous method takes a `CancellationToken` as its
  last parameter and passes it to every call that accepts one.
- **`ConfigureAwait(false)`** in library code.
- **Logging through `LogMessages`.** Add a `[LoggerMessage]` method with the next free
  event id in its range instead of calling `LogInformation` directly.

  | Range | Area |
  | --- | --- |
  | 1000–1999 | HTTP |
  | 2000–2999 | Storage |
  | 3000–3999 | Ingestion |
  | 4000–4999 | Worker |
  | 5000–5999 | Startup and file locations |

- **Options are validated.** Every new setting gets a default, a rule in the validator, a
  test, and a row in [configuration.md](configuration.md).
- **Schema changes are migrations.** Append to `SchemaMigrations.All`; never edit a released
  migration. Document the change in [database.md](database.md).
- **Tests without mocks.** See [testing.md](testing.md).
- **Sealed by default.** Classes are `sealed` unless designed for inheritance.
- **File names keep their case.** The main development machine runs Windows, where a
  case-only rename is invisible to the file system and confuses Git. Choose a new name
  instead.

## File locations

Never resolve a path against the current working directory. Relative paths go through
`HnSqlitePaths` (`ResolveDataFile` for files that hold data, `ResolveStateDirectory` for
logs and other state) via an `IPostConfigureOptions<T>`, so options always carry absolute
paths by the time a component reads them. See [configuration.md](configuration.md#file-locations).

## Linux packaging

`packaging/linux/install-hnsqlite.sh` and `packaging/linux/hnsqlite.service` are copied into
every Linux release archive. Both must keep LF line endings (enforced by `.gitattributes`).
CI runs ShellCheck on the script and `systemd-analyze verify` on the unit:

```bash
shellcheck --severity=style packaging/linux/install-hnsqlite.sh
```

## Adding a setting

1. Add the property with its default to `HnSqliteOptions`.
2. Add a rule to `HnSqliteOptionsValidator` and a case to `HnSqliteOptionsValidatorTests`.
3. Add it to `HnSqlite.Console/appsettings.json`.
4. Document it in [configuration.md](configuration.md).

## Project dumps for AI review

`Export.ps1` writes the source tree into `docs/llm/dump.txt` so it can be pasted into an AI
assistant.

```powershell
.\Export.ps1
```
