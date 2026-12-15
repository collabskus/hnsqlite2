using HnSqlite.Core.Paths;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Configuration;

public sealed class HnSqliteOptionsPathResolver(HnSqlitePaths paths) : IPostConfigureOptions<HnSqliteOptions>
{
    public void PostConfigure(string? name, HnSqliteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            return;
        }

        var resolved = paths.ResolveDataFile(options.DatabasePath);
        options.DatabasePath = resolved.FullPath;
        options.DatabaseLocation = resolved.Location;
    }
}
