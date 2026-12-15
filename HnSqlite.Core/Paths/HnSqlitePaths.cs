using System.Diagnostics.CodeAnalysis;

namespace HnSqlite.Core.Paths;

public sealed class HnSqlitePaths
{
    public const string ApplicationFolderName = "hnsqlite";

    public const string ConfigurationFileName = "appsettings.json";

    public const string ConfigHomeVariable = "XDG_CONFIG_HOME";

    public const string DataHomeVariable = "XDG_DATA_HOME";

    public const string StateHomeVariable = "XDG_STATE_HOME";

    private const string WriteProbePrefix = ".hnsqlite-write-probe-";

    public HnSqlitePaths(
        string applicationDirectory,
        string workingDirectory,
        string? home,
        string? configurationDirectory,
        string? dataDirectory,
        string? stateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        ApplicationDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(applicationDirectory));
        WorkingDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workingDirectory));
        Home = NormalizeOptional(home);
        ConfigurationDirectory = NormalizeOptional(configurationDirectory);
        DataDirectory = NormalizeOptional(dataDirectory);
        StateDirectory = NormalizeOptional(stateDirectory);
    }

    public string ApplicationDirectory { get; }

    public string WorkingDirectory { get; }

    public string? Home { get; }

    public string? ConfigurationDirectory { get; }

    public string? DataDirectory { get; }

    public string? StateDirectory { get; }

    public static HnSqlitePaths FromEnvironment() =>
        Create(AppContext.BaseDirectory, Environment.CurrentDirectory, Environment.GetEnvironmentVariable, HostFolders.Current);

    public static HnSqlitePaths Create(
        string applicationDirectory,
        string workingDirectory,
        Func<string, string?> getEnvironmentVariable,
        HostFolders folders)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(folders);

        var home = IsAbsolute(folders.Home) ? folders.Home : null;

        return new HnSqlitePaths(
            applicationDirectory,
            workingDirectory,
            home,
            Locate(getEnvironmentVariable(ConfigHomeVariable), folders.IsWindows ? folders.RoamingAppData : Join(home, ".config")),
            Locate(getEnvironmentVariable(DataHomeVariable), folders.IsWindows ? folders.LocalAppData : Join(home, ".local", "share")),
            Locate(getEnvironmentVariable(StateHomeVariable), folders.IsWindows ? folders.LocalAppData : Join(home, ".local", "state")));
    }

    public IReadOnlyList<string> GetUserConfigurationFiles(string environmentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);

        if (ConfigurationDirectory is null || PathsEqual(ConfigurationDirectory, ApplicationDirectory))
        {
            return [];
        }

        return
        [
            Path.Combine(ConfigurationDirectory, ConfigurationFileName),
            Path.Combine(ConfigurationDirectory, $"appsettings.{environmentName}.json"),
        ];
    }

    public ResolvedPath ResolveDataFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (TryResolveExplicit(path, out var explicitPath))
        {
            return new ResolvedPath(explicitPath, PathLocation.Explicit);
        }

        var candidates = GetCandidates(DataDirectory, path);

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate.FullPath))
            {
                return candidate;
            }
        }

        foreach (var candidate in candidates)
        {
            if (TryEnsureWritableDirectory(Path.GetDirectoryName(candidate.FullPath)))
            {
                return candidate;
            }
        }

        var tried = string.Join(", ", candidates.Select(static candidate => Path.GetDirectoryName(candidate.FullPath)));
        throw new InvalidOperationException(
            $"HnSqlite could not find a writable folder for '{path}'. Tried: {tried}. Set HnSqlite:DatabasePath to an absolute path in a folder the current user can write to.");
    }

    public ResolvedPath ResolveStateDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (TryResolveExplicit(path, out var explicitPath))
        {
            return new ResolvedPath(explicitPath, PathLocation.Explicit);
        }

        var candidates = GetCandidates(StateDirectory, path);

        foreach (var candidate in candidates)
        {
            if (TryEnsureWritableDirectory(candidate.FullPath))
            {
                return candidate;
            }
        }

        return candidates[^1];
    }

    public static bool TryEnsureWritableDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(directory);
            }
            else
            {
                Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var probe = Path.Combine(directory, WriteProbePrefix + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    public static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private ResolvedPath[] GetCandidates(string? standardDirectory, string path)
    {
        var application = new ResolvedPath(Path.GetFullPath(Path.Join(ApplicationDirectory, path)), PathLocation.ApplicationDirectory);

        if (standardDirectory is null || PathsEqual(standardDirectory, ApplicationDirectory))
        {
            return [application];
        }

        return
        [
            new ResolvedPath(Path.GetFullPath(Path.Join(standardDirectory, path)), PathLocation.Standard),
            application,
        ];
    }

    private bool TryResolveExplicit(string path, out string fullPath)
    {
        if (Home is not null && (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal)))
        {
            fullPath = Path.GetFullPath(Path.Join(Home, path[1..]));
            return true;
        }

        if (Path.IsPathFullyQualified(path))
        {
            fullPath = Path.GetFullPath(path);
            return true;
        }

        fullPath = string.Empty;
        return false;
    }

    private static string? Locate(string? variableValue, string? fallbackBase)
    {
        var baseDirectory = IsAbsolute(variableValue) ? variableValue : fallbackBase;
        return IsAbsolute(baseDirectory) ? Path.Combine(baseDirectory, ApplicationFolderName) : null;
    }

    private static string? Join(string? root, params string[] parts) =>
        root is null ? null : Path.Combine([root, .. parts]);

    private static bool IsAbsolute([NotNullWhen(true)] string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    private static string? NormalizeOptional(string? path) =>
        IsAbsolute(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null;
}
