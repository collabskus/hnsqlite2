# Testing

## Running the tests

```bash
dotnet test --solution HnSqlite.slnx
```

The solution uses [xUnit.net v3](https://xunit.net/) on
[Microsoft Testing Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro).
`global.json` selects Microsoft Testing Platform as the `dotnet test` runner, which the
.NET 10 and later SDKs require for this setup.

The test project is an executable, so it can also be run directly:

```bash
dotnet run --project HnSqlite.Tests
dotnet run --project HnSqlite.Tests -- --filter-class "HnSqlite.Tests.Storage.ItemStoreTests"
```

Visual Studio 2026 and Rider discover the tests through Test Explorer as usual.

## No mocks

The suite deliberately uses no mocking library and no hand-written fakes of the code under
test. Each test exercises real components:

| Dependency | What the tests use |
| --- | --- |
| SQLite | Real database files in a unique temporary folder per test |
| Hacker News API | `HackerNewsTestServer`, a real Kestrel server on a random loopback port that serves the same JSON shapes as the API |
| HTTP | The production `HttpClient` from `HackerNewsClient.CreateHttpClient` |
| Time | `TimeProvider.System` with short intervals and delays |
| Logging | `NullLogger<T>` for components, real files for the file logger |
| Configuration and DI | Real `ConfigurationBuilder`, `ServiceCollection` and generic host |
| File locations | Real folders; an unwritable location is simulated with a regular file where a folder is expected, which fails on every OS and even as root |

`HackerNewsTestServer` can also inject behaviour that the real API shows occasionally:
transient `503` responses, fixed status codes, slow responses and ids that return `null`.
It counts requests per path so tests can assert how many calls were made.

## What is covered

| Area | Test class |
| --- | --- |
| Option validation | `HnSqliteOptionsValidatorTests`, `FileLoggingOptionsValidatorTests` |
| Retry classification and back-off | `TransientFailurePolicyTests` |
| JSON contract | `HackerNewsJsonContextTests` |
| HTTP client: success, retries, permanent errors, timeouts, cancellation | `HackerNewsClientTests` |
| Schema migrations | `SchemaMigrationsTests` |
| SQLite store: schema, WAL, legacy upgrade, upserts, failures, high-water mark, cancellation | `ItemStoreTests` |
| Ingestion: backfill, resume, batching, retries, abandonment, deleted and dead items | `ItemIngestorTests` |
| Background worker: start, later ticks, failed cycles, graceful stop | `IngestionWorkerTests` |
| File logging: format, naming, append, roll-over, retention, concurrency | `FileLog*Tests`, `FileLoggerProviderTests` |
| Service registration and an end-to-end host run | `ServiceRegistrationTests` |
| XDG and Windows folder selection, path resolution, fallback to the executable folder | `HnSqlitePathsTests` |
| Startup report, stray database warning, options path resolution | `StartupReporterTests` |

## Live API test

`HackerNewsClientTests.LiveApi_ReturnsTheFirstItem` talks to the real API. It is marked
`Explicit`, so it only runs when requested:

```bash
dotnet run --project HnSqlite.Tests -- --explicit only
```

## Conventions

- Every asynchronous call passes `TestContext.Current.CancellationToken`, so a cancelled
  test run stops promptly.
- Tests that wait for background work poll with `Eventually.SucceedsAsync` and a generous
  timeout instead of sleeping for fixed periods.
- Temporary folders are deleted after each test; SQLite connection pools are cleared first
  so that Windows can delete the files.
- Test names describe behaviour: `Subject_ExpectedBehaviour`.
