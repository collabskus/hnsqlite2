using HnSqlite.Core.Configuration;

namespace HnSqlite.Tests.Infrastructure;

public static class TestSettings
{
    public static Uri UnusedBaseAddress { get; } = new("http://127.0.0.1:9/v0/");

    public static HnSqliteOptions Create(string databasePath, Uri? baseAddress = null) => new()
    {
        BaseAddress = baseAddress ?? UnusedBaseAddress,
        DatabasePath = databasePath,
        PollInterval = TimeSpan.FromMilliseconds(100),
        InitialBackfillCount = 10,
        BatchSize = 4,
        MaxConcurrency = 4,
        MaxItemAttempts = 3,
        MaxRequestRetries = 2,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        RequestTimeout = TimeSpan.FromSeconds(10),
    };
}
