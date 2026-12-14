using HnSqlite.Core.Logging;
using Microsoft.Extensions.Logging;

namespace HnSqlite.Tests.Logging;

public sealed class FileLogFormatterTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 12, 14, 19, 56, 44, 123, TimeSpan.Zero);

    [Fact]
    public void Format_ProducesPipeSeparatedLine()
    {
        var entry = new FileLogEntry(Timestamp, LogLevel.Information, "HnSqlite.Test", new EventId(1), "Hello", null);

        var text = FileLogFormatter.Format(entry);

        Assert.Equal($"2026-12-14T19:56:44.1230000Z | INFO | HnSqlite.Test | Hello{Environment.NewLine}", text);
    }

    [Fact]
    public void Format_ConvertsTimestampsToUtc()
    {
        var local = new DateTimeOffset(2026, 12, 14, 14, 56, 44, 123, TimeSpan.FromHours(-5));
        var entry = new FileLogEntry(local, LogLevel.Warning, "C", default, "M", null);

        var text = FileLogFormatter.Format(entry);

        Assert.StartsWith("2026-12-14T19:56:44.1230000Z", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_AppendsExceptionDetails()
    {
        var exception = new InvalidOperationException("Something broke");
        var entry = new FileLogEntry(Timestamp, LogLevel.Error, "C", default, "Failed", exception);

        var text = FileLogFormatter.Format(entry);

        Assert.Contains("| FAIL | C | Failed", text, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: Something broke", text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LogLevel.Trace, "TRCE")]
    [InlineData(LogLevel.Debug, "DBUG")]
    [InlineData(LogLevel.Information, "INFO")]
    [InlineData(LogLevel.Warning, "WARN")]
    [InlineData(LogLevel.Error, "FAIL")]
    [InlineData(LogLevel.Critical, "CRIT")]
    [InlineData(LogLevel.None, "NONE")]
    public void GetLevelText_UsesFourLetterCodes(LogLevel level, string expected)
    {
        Assert.Equal(expected, FileLogFormatter.GetLevelText(level));
    }
}
