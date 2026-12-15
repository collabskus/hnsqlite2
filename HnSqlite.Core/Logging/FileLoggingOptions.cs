using HnSqlite.Core.Paths;

namespace HnSqlite.Core.Logging;

public sealed class FileLoggingOptions
{
    public const string SectionName = "FileLogging";

    public bool Enabled { get; set; } = true;

    public string Directory { get; set; } = "logs";

    public PathLocation DirectoryLocation { get; internal set; }

    public int RetainedFileCountLimit { get; set; } = 14;

    public long FileSizeLimitBytes { get; set; } = 50L * 1024 * 1024;

    public int QueueCapacity { get; set; } = 10_000;
}
