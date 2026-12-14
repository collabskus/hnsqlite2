using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Configuration;

public sealed class HnSqliteOptionsValidator : IValidateOptions<HnSqliteOptions>
{
    public const int MaximumBatchSize = 10_000;

    public const int MaximumConcurrency = 64;

    public const int MaximumRequestRetries = 10;

    public ValidateOptionsResult Validate(string? name, HnSqliteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        var prefix = HnSqliteOptions.SectionName;

        if (options.BaseAddress is null || !options.BaseAddress.IsAbsoluteUri)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.BaseAddress)} must be an absolute URI.");
        }
        else
        {
            if (options.BaseAddress.Scheme != Uri.UriSchemeHttps && options.BaseAddress.Scheme != Uri.UriSchemeHttp)
            {
                failures.Add($"{prefix}:{nameof(HnSqliteOptions.BaseAddress)} must use http or https.");
            }

            if (!options.BaseAddress.AbsolutePath.EndsWith('/'))
            {
                failures.Add($"{prefix}:{nameof(HnSqliteOptions.BaseAddress)} must end with '/'.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.DatabasePath)} must not be empty.");
        }

        if (options.PollInterval <= TimeSpan.Zero)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.PollInterval)} must be greater than zero.");
        }

        if (options.InitialBackfillCount < 0)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.InitialBackfillCount)} must not be negative.");
        }

        if (options.BatchSize is < 1 or > MaximumBatchSize)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.BatchSize)} must be between 1 and {MaximumBatchSize}.");
        }

        if (options.MaxConcurrency is < 1 or > MaximumConcurrency)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.MaxConcurrency)} must be between 1 and {MaximumConcurrency}.");
        }

        if (options.MaxItemAttempts < 1)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.MaxItemAttempts)} must be at least 1.");
        }

        if (options.MaxRequestRetries is < 0 or > MaximumRequestRetries)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.MaxRequestRetries)} must be between 0 and {MaximumRequestRetries}.");
        }

        if (options.RetryBaseDelay < TimeSpan.Zero)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.RetryBaseDelay)} must not be negative.");
        }

        if (options.RequestTimeout <= TimeSpan.Zero)
        {
            failures.Add($"{prefix}:{nameof(HnSqliteOptions.RequestTimeout)} must be greater than zero.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
