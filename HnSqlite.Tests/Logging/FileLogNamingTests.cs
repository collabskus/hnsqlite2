using HnSqlite.Core.Logging;
using HnSqlite.Tests.Infrastructure;

namespace HnSqlite.Tests.Logging;

public sealed class FileLogNamingTests
{
    [Fact]
    public void GetFileName_MatchesTheOriginalDailyFileName()
    {
        Assert.Equal("logs-2026-12-14.txt", FileLogNaming.GetFileName(new DateOnly(2026, 12, 14), 0));
    }

    [Fact]
    public void GetFileName_AppendsSequenceForRolledFiles()
    {
        Assert.Equal("logs-2026-01-02.3.txt", FileLogNaming.GetFileName(new DateOnly(2026, 1, 2), 3));
    }

    [Fact]
    public void GetFileName_RejectsNegativeSequence()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FileLogNaming.GetFileName(new DateOnly(2026, 1, 2), -1));
    }

    [Theory]
    [InlineData("logs-2026-12-14.txt", 2026, 12, 14, 0)]
    [InlineData("logs-2026-12-14.1.txt", 2026, 12, 14, 1)]
    [InlineData("logs-2020-02-29.42.txt", 2020, 2, 29, 42)]
    public void TryParse_AcceptsValidNames(string fileName, int year, int month, int day, int sequence)
    {
        Assert.True(FileLogNaming.TryParse(fileName, out var date, out var parsedSequence));
        Assert.Equal(new DateOnly(year, month, day), date);
        Assert.Equal(sequence, parsedSequence);
    }

    [Theory]
    [InlineData("")]
    [InlineData("logs-.txt")]
    [InlineData("logs-2026-12-14.log")]
    [InlineData("other-2026-12-14.txt")]
    [InlineData("logs-2026-13-14.txt")]
    [InlineData("logs-2026-12-14.0.txt")]
    [InlineData("logs-2026-12-14.x.txt")]
    [InlineData("logs-2026-12-14-extra.txt")]
    public void TryParse_RejectsInvalidNames(string fileName)
    {
        Assert.False(FileLogNaming.TryParse(fileName, out _, out _));
    }

    [Fact]
    public void SelectFilesToDelete_KeepsTheNewestFiles()
    {
        string[] names =
        [
            "logs-2026-12-10.txt",
            "logs-2026-12-12.txt",
            "logs-2026-12-12.1.txt",
            "logs-2026-12-11.txt",
            "logs-2026-12-13.txt",
            "unrelated.txt",
        ];

        var toDelete = FileLogNaming.SelectFilesToDelete(names, 3);

        Assert.Equal(new[] { "logs-2026-12-11.txt", "logs-2026-12-10.txt" }, toDelete);
    }

    [Fact]
    public void SelectFilesToDelete_ReturnsNothingWhenUnderTheLimit()
    {
        Assert.Empty(FileLogNaming.SelectFilesToDelete(["logs-2026-12-10.txt"], 5));
    }

    [Fact]
    public void FindHighestSequence_ReadsTheDirectory()
    {
        using var directory = new TemporaryDirectory();
        var date = new DateOnly(2026, 12, 14);
        File.WriteAllText(directory.Combine("logs-2026-12-14.txt"), "a");
        File.WriteAllText(directory.Combine("logs-2026-12-14.2.txt"), "b");
        File.WriteAllText(directory.Combine("logs-2026-12-13.9.txt"), "c");

        Assert.Equal(2, FileLogNaming.FindHighestSequence(directory.FullPath, date));
        Assert.Equal(0, FileLogNaming.FindHighestSequence(directory.Combine("missing"), date));
    }
}
