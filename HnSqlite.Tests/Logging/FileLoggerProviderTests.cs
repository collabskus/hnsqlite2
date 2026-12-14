using HnSqlite.Core.Logging;
using HnSqlite.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Tests.Logging;

public sealed class FileLoggerProviderTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void Entries_AreWrittenToTodaysFile()
    {
        var provider = CreateProvider();
        var logger = provider.CreateLogger("HnSqlite.Category");

        logger.LogInformation("Upserted item {ItemId}", 42);
        logger.LogWarning("Careful");
        provider.Dispose();

        var content = File.ReadAllText(TodaysFile(0));
        Assert.Contains("| INFO | HnSqlite.Category | Upserted item 42", content, StringComparison.Ordinal);
        Assert.Contains("| WARN | HnSqlite.Category | Careful", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Exceptions_AreWritten()
    {
        var provider = CreateProvider();
        var logger = provider.CreateLogger("C");

        logger.LogError(new InvalidOperationException("Kaboom"), "Cycle failed");
        provider.Dispose();

        var content = File.ReadAllText(TodaysFile(0));
        Assert.Contains("Cycle failed", content, StringComparison.Ordinal);
        Assert.Contains("Kaboom", content, StringComparison.Ordinal);
    }

    [Fact]
    public void ExistingFileForToday_IsAppendedTo()
    {
        Directory.CreateDirectory(LogDirectory);
        File.WriteAllText(TodaysFile(0), "previous line" + Environment.NewLine);
        var provider = CreateProvider();

        provider.CreateLogger("C").LogInformation("new line");
        provider.Dispose();

        var lines = File.ReadAllLines(TodaysFile(0));
        Assert.Equal("previous line", lines[0]);
        Assert.Contains("new line", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Files_RollOverWhenTheSizeLimitIsReached()
    {
        var provider = CreateProvider(options =>
        {
            options.FileSizeLimitBytes = FileLoggingOptionsValidator.MinimumFileSizeLimitBytes;
            options.RetainedFileCountLimit = 100;
        });
        var logger = provider.CreateLogger("C");

        for (var index = 0; index < 60; index++)
        {
            logger.LogInformation("Message {Index} {Padding}", index, new string('x', 80));
        }

        provider.Dispose();

        var files = Directory.GetFiles(LogDirectory, FileLogNaming.SearchPattern);
        Assert.True(files.Length > 1);
        Assert.All(files, static file => Assert.True(new FileInfo(file).Length <= FileLoggingOptionsValidator.MinimumFileSizeLimitBytes));
        Assert.True(File.Exists(TodaysFile(1)));

        var allText = string.Concat(files.Select(static file => File.ReadAllText(file)));
        for (var index = 0; index < 60; index++)
        {
            Assert.Contains($"Message {index} ", allText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OldFiles_AreRemovedBeyondTheRetentionLimit()
    {
        Directory.CreateDirectory(LogDirectory);
        foreach (var day in new[] { 1, 2, 3, 4, 5 })
        {
            File.WriteAllText(Path.Combine(LogDirectory, FileLogNaming.GetFileName(new DateOnly(2020, 1, day), 0)), "old");
        }

        var provider = CreateProvider(options => options.RetainedFileCountLimit = 3);
        provider.CreateLogger("C").LogInformation("today");
        provider.Dispose();

        var remaining = Directory.GetFiles(LogDirectory, FileLogNaming.SearchPattern)
            .Select(static path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(3, remaining.Length);
        Assert.Contains(Path.GetFileName(TodaysFile(0)), remaining);
        Assert.Contains("logs-2020-01-05.txt", remaining);
        Assert.Contains("logs-2020-01-04.txt", remaining);
        Assert.DoesNotContain("logs-2020-01-01.txt", remaining);
    }

    [Fact]
    public void DisabledProvider_WritesNothing()
    {
        var provider = CreateProvider(options => options.Enabled = false);
        var logger = provider.CreateLogger("C");

        logger.LogInformation("ignored");
        provider.Dispose();

        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.False(Directory.Exists(LogDirectory));
    }

    [Fact]
    public void Logger_ReportsEnablement()
    {
        using var provider = CreateProvider();
        var logger = provider.CreateLogger("C");

        Assert.True(logger.IsEnabled(LogLevel.Trace));
        Assert.True(logger.IsEnabled(LogLevel.Critical));
        Assert.False(logger.IsEnabled(LogLevel.None));
        Assert.Null(logger.BeginScope("scope"));
    }

    [Fact]
    public void LoggingAfterDispose_IsIgnored()
    {
        var provider = CreateProvider();
        var logger = provider.CreateLogger("C");
        provider.Dispose();

        logger.LogInformation("late");
        provider.Dispose();

        Assert.False(logger.IsEnabled(LogLevel.Information));
    }

    [Fact]
    public void ConcurrentWriters_AreAllPersisted()
    {
        var provider = CreateProvider();

        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
            provider.CreateLogger($"Writer{index % 8}").LogInformation("Entry {Index}", index));
        provider.Dispose();

        var lines = File.ReadAllLines(TodaysFile(0));
        Assert.Equal(200, lines.Length);
    }

    [Fact]
    public void LogDirectory_IsResolvedToAFullPath()
    {
        using var provider = CreateProvider();

        Assert.Equal(LogDirectory, provider.LogDirectory);
    }

    private string LogDirectory => _directory.Combine("logs");

    private string TodaysFile(int sequence) =>
        Path.Combine(LogDirectory, FileLogNaming.GetFileName(DateOnly.FromDateTime(DateTime.UtcNow), sequence));

    private FileLoggerProvider CreateProvider(Action<FileLoggingOptions>? configure = null)
    {
        var options = new FileLoggingOptions { Directory = LogDirectory };
        configure?.Invoke(options);
        return new FileLoggerProvider(Options.Create(options), TimeProvider.System);
    }
}
