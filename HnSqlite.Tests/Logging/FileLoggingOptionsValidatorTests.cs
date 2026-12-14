using HnSqlite.Core.Logging;

namespace HnSqlite.Tests.Logging;

public sealed class FileLoggingOptionsValidatorTests
{
    private readonly FileLoggingOptionsValidator _validator = new();

    [Fact]
    public void Defaults_AreValid()
    {
        var result = _validator.Validate(null, new FileLoggingOptions());

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Fact]
    public void Defaults_KeepLogGrowthBounded()
    {
        var options = new FileLoggingOptions();

        Assert.Equal(14, options.RetainedFileCountLimit);
        Assert.Equal(50L * 1024 * 1024, options.FileSizeLimitBytes);
    }

    [Theory]
    [InlineData("", 14, 1024L, 10, "Directory")]
    [InlineData("logs", 0, 1024L, 10, "RetainedFileCountLimit")]
    [InlineData("logs", 14, 1023L, 10, "FileSizeLimitBytes")]
    [InlineData("logs", 14, 1024L, 0, "QueueCapacity")]
    public void InvalidValue_FailsWithPropertyName(string directory, int retained, long sizeLimit, int queueCapacity, string propertyName)
    {
        var options = new FileLoggingOptions
        {
            Directory = directory,
            RetainedFileCountLimit = retained,
            FileSizeLimitBytes = sizeLimit,
            QueueCapacity = queueCapacity,
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains($"FileLogging:{propertyName}", result.FailureMessage, StringComparison.Ordinal);
    }
}
