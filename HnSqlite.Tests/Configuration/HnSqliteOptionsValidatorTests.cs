using HnSqlite.Core.Configuration;

namespace HnSqlite.Tests.Configuration;

public sealed class HnSqliteOptionsValidatorTests
{
    private readonly HnSqliteOptionsValidator _validator = new();

    [Fact]
    public void Defaults_AreValid()
    {
        var result = _validator.Validate(null, new HnSqliteOptions());

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Fact]
    public void Defaults_MatchTheOriginalProgramBehaviour()
    {
        var options = new HnSqliteOptions();

        Assert.Equal(new Uri("https://hacker-news.firebaseio.com/v0/"), options.BaseAddress);
        Assert.Equal("hackernews.sqlite", options.DatabasePath);
        Assert.Equal(TimeSpan.FromSeconds(30), options.PollInterval);
        Assert.Equal(100, options.InitialBackfillCount);
    }

    [Theory]
    [InlineData("relative-base-address", "BaseAddress")]
    [InlineData("ftp-base-address", "BaseAddress")]
    [InlineData("base-address-without-trailing-slash", "BaseAddress")]
    [InlineData("empty-database-path", "DatabasePath")]
    [InlineData("whitespace-database-path", "DatabasePath")]
    [InlineData("zero-poll-interval", "PollInterval")]
    [InlineData("negative-poll-interval", "PollInterval")]
    [InlineData("negative-backfill", "InitialBackfillCount")]
    [InlineData("zero-batch-size", "BatchSize")]
    [InlineData("huge-batch-size", "BatchSize")]
    [InlineData("zero-concurrency", "MaxConcurrency")]
    [InlineData("huge-concurrency", "MaxConcurrency")]
    [InlineData("zero-item-attempts", "MaxItemAttempts")]
    [InlineData("negative-request-retries", "MaxRequestRetries")]
    [InlineData("huge-request-retries", "MaxRequestRetries")]
    [InlineData("negative-retry-delay", "RetryBaseDelay")]
    [InlineData("zero-request-timeout", "RequestTimeout")]
    public void InvalidValue_FailsWithPropertyName(string scenario, string propertyName)
    {
        var options = new HnSqliteOptions();
        Apply(scenario, options);

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains($"HnSqlite:{propertyName}", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void MultipleInvalidValues_AreAllReported()
    {
        var options = new HnSqliteOptions
        {
            BatchSize = 0,
            MaxConcurrency = 0,
            DatabasePath = string.Empty,
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.NotNull(result.Failures);
        Assert.Equal(3, result.Failures.Count());
    }

    [Fact]
    public void BoundaryValues_AreAccepted()
    {
        var options = new HnSqliteOptions
        {
            InitialBackfillCount = 0,
            BatchSize = HnSqliteOptionsValidator.MaximumBatchSize,
            MaxConcurrency = HnSqliteOptionsValidator.MaximumConcurrency,
            MaxItemAttempts = 1,
            MaxRequestRetries = 0,
            RetryBaseDelay = TimeSpan.Zero,
            BaseAddress = new Uri("http://localhost:8080/v0/"),
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Fact]
    public void NullOptions_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _validator.Validate(null, null!));
    }

    private static void Apply(string scenario, HnSqliteOptions options)
    {
        switch (scenario)
        {
            case "relative-base-address":
                options.BaseAddress = new Uri("v0/", UriKind.Relative);
                break;
            case "ftp-base-address":
                options.BaseAddress = new Uri("ftp://example.com/v0/");
                break;
            case "base-address-without-trailing-slash":
                options.BaseAddress = new Uri("https://hacker-news.firebaseio.com/v0");
                break;
            case "empty-database-path":
                options.DatabasePath = string.Empty;
                break;
            case "whitespace-database-path":
                options.DatabasePath = "   ";
                break;
            case "zero-poll-interval":
                options.PollInterval = TimeSpan.Zero;
                break;
            case "negative-poll-interval":
                options.PollInterval = TimeSpan.FromSeconds(-1);
                break;
            case "negative-backfill":
                options.InitialBackfillCount = -1;
                break;
            case "zero-batch-size":
                options.BatchSize = 0;
                break;
            case "huge-batch-size":
                options.BatchSize = HnSqliteOptionsValidator.MaximumBatchSize + 1;
                break;
            case "zero-concurrency":
                options.MaxConcurrency = 0;
                break;
            case "huge-concurrency":
                options.MaxConcurrency = HnSqliteOptionsValidator.MaximumConcurrency + 1;
                break;
            case "zero-item-attempts":
                options.MaxItemAttempts = 0;
                break;
            case "negative-request-retries":
                options.MaxRequestRetries = -1;
                break;
            case "huge-request-retries":
                options.MaxRequestRetries = HnSqliteOptionsValidator.MaximumRequestRetries + 1;
                break;
            case "negative-retry-delay":
                options.RetryBaseDelay = TimeSpan.FromMilliseconds(-1);
                break;
            case "zero-request-timeout":
                options.RequestTimeout = TimeSpan.Zero;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown scenario.");
        }
    }
}
