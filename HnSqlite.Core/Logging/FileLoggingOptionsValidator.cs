using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Logging;

public sealed class FileLoggingOptionsValidator : IValidateOptions<FileLoggingOptions>
{
    public const long MinimumFileSizeLimitBytes = 1024;

    public ValidateOptionsResult Validate(string? name, FileLoggingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        var prefix = FileLoggingOptions.SectionName;

        if (string.IsNullOrWhiteSpace(options.Directory))
        {
            failures.Add($"{prefix}:{nameof(FileLoggingOptions.Directory)} must not be empty.");
        }

        if (options.RetainedFileCountLimit < 1)
        {
            failures.Add($"{prefix}:{nameof(FileLoggingOptions.RetainedFileCountLimit)} must be at least 1.");
        }

        if (options.FileSizeLimitBytes < MinimumFileSizeLimitBytes)
        {
            failures.Add($"{prefix}:{nameof(FileLoggingOptions.FileSizeLimitBytes)} must be at least {MinimumFileSizeLimitBytes}.");
        }

        if (options.QueueCapacity < 1)
        {
            failures.Add($"{prefix}:{nameof(FileLoggingOptions.QueueCapacity)} must be at least 1.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
