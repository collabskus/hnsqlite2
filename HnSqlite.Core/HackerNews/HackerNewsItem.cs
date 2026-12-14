namespace HnSqlite.Core.HackerNews;

public sealed record HackerNewsItem
{
    public long Id { get; init; }

    public bool Deleted { get; init; }

    public bool Dead { get; init; }

    public string? Type { get; init; }

    public string? By { get; init; }

    public long Time { get; init; }

    public string? Text { get; init; }

    public long? Parent { get; init; }

    public long? Poll { get; init; }

    public IReadOnlyList<long>? Kids { get; init; }

    public string? Url { get; init; }

    public int? Score { get; init; }

    public string? Title { get; init; }

    public IReadOnlyList<long>? Parts { get; init; }

    public int? Descendants { get; init; }
}
