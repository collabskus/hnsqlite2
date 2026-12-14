using Microsoft.Extensions.Logging;

namespace HnSqlite.Core.Logging;

public sealed record FileLogEntry(
    DateTimeOffset Timestamp,
    LogLevel Level,
    string Category,
    EventId EventId,
    string Message,
    Exception? Exception);
