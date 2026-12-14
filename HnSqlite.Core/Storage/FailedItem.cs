namespace HnSqlite.Core.Storage;

public sealed record FailedItem(long Id, int Attempts, string? LastError, DateTimeOffset LastAttemptAt);
