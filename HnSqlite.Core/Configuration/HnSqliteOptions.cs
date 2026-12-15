using HnSqlite.Core.Paths;

namespace HnSqlite.Core.Configuration;

public sealed class HnSqliteOptions
{
    public const string SectionName = "HnSqlite";

    public Uri BaseAddress { get; set; } = new("https://hacker-news.firebaseio.com/v0/");

    public string DatabasePath { get; set; } = "hackernews.sqlite";

    public PathLocation DatabaseLocation { get; internal set; }

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);

    public int InitialBackfillCount { get; set; } = 100;

    public int BatchSize { get; set; } = 100;

    public int MaxConcurrency { get; set; } = 8;

    public int MaxItemAttempts { get; set; } = 10;

    public int MaxRequestRetries { get; set; } = 3;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
