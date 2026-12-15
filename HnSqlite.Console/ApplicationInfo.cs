using System.Reflection;

namespace HnSqlite.Console;

internal static class ApplicationInfo
{
    public const string Name = "HnSqlite";

    public static string Version { get; } =
        typeof(ApplicationInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(ApplicationInfo).Assembly.GetName().Version?.ToString(3)
        ?? "unknown";

    public static string Usage { get; } =
        $"""
        {Name} {Version}
        Archives Hacker News items into a local SQLite database.

        Usage:
          HnSqlite.Console [--Section:Key=Value ...]   Run the archiver until stopped
          HnSqlite.Console --paths [--Section:Key=Value ...]
                                                      Show where configuration, the database and logs live
          HnSqlite.Console --version                  Show the version
          HnSqlite.Console --help                     Show this help

        Documentation: https://github.com/collabskus/hnsqlite2
        """;
}
