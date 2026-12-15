using HnSqlite.Core.Paths;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Logging;

public sealed class FileLoggingOptionsPathResolver(HnSqlitePaths paths) : IPostConfigureOptions<FileLoggingOptions>
{
    public void PostConfigure(string? name, FileLoggingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled || string.IsNullOrWhiteSpace(options.Directory))
        {
            return;
        }

        var resolved = paths.ResolveStateDirectory(options.Directory);
        options.Directory = resolved.FullPath;
        options.DirectoryLocation = resolved.Location;
    }
}
