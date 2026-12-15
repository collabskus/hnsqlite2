using HnSqlite.Core.Configuration;
using HnSqlite.Core.Logging;
using HnSqlite.Core.Paths;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HnSqlite.Console;

internal static class PathReport
{
    public static void Write(TextWriter output, IServiceProvider services, HnSqlitePaths paths, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(paths);

        var settings = services.GetRequiredService<IOptions<HnSqliteOptions>>().Value;
        var logging = services.GetRequiredService<IOptions<FileLoggingOptions>>().Value;

        output.WriteLine($"{ApplicationInfo.Name} {ApplicationInfo.Version}");
        output.WriteLine();
        output.WriteLine($"Executable folder:  {paths.ApplicationDirectory}");
        output.WriteLine($"Working directory:  {paths.WorkingDirectory} (not used for any file)");
        output.WriteLine();
        output.WriteLine("Configuration files, later files override earlier ones:");

        string[] configurationFiles =
        [
            Path.Combine(paths.ApplicationDirectory, HnSqlitePaths.ConfigurationFileName),
            Path.Combine(paths.ApplicationDirectory, $"appsettings.{environmentName}.json"),
            .. paths.GetUserConfigurationFiles(environmentName),
        ];

        foreach (var file in configurationFiles)
        {
            output.WriteLine($"  {file} [{(File.Exists(file) ? "found" : "not present")}]");
        }

        output.WriteLine("  then environment variables, then command-line arguments");
        output.WriteLine();
        output.WriteLine($"Database:    {settings.DatabasePath}");
        output.WriteLine($"             {Describe(settings.DatabaseLocation)}; {(File.Exists(settings.DatabasePath) ? "the file exists" : "the file will be created on first start")}");
        output.WriteLine();

        if (logging.Enabled)
        {
            output.WriteLine($"Log folder:  {logging.Directory}");
            output.WriteLine($"             {Describe(logging.DirectoryLocation)}");
        }
        else
        {
            output.WriteLine("Log folder:  file logging is disabled");
        }
    }

    private static string Describe(PathLocation location) => location switch
    {
        PathLocation.Explicit => "configured as an absolute path",
        PathLocation.Standard => "standard per-user folder (XDG base directory)",
        PathLocation.ApplicationDirectory => "next to the executable, because the standard folder is not writable or a file already exists here",
        _ => location.ToString(),
    };
}
