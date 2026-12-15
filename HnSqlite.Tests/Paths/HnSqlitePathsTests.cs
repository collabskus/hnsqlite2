using HnSqlite.Core.Paths;
using HnSqlite.Tests.Infrastructure;

namespace HnSqlite.Tests.Paths;

public sealed class HnSqlitePathsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void Create_UsesXdgVariablesWhenTheyAreAbsolute()
    {
        var variables = new Dictionary<string, string?>
        {
            [HnSqlitePaths.ConfigHomeVariable] = _directory.Combine("xdg-config"),
            [HnSqlitePaths.DataHomeVariable] = _directory.Combine("xdg-data"),
            [HnSqlitePaths.StateHomeVariable] = _directory.Combine("xdg-state"),
        };

        var paths = Create(variables, new HostFolders(false, _directory.Combine("home"), null, null));

        Assert.Equal(_directory.Combine(Path.Combine("xdg-config", "hnsqlite")), paths.ConfigurationDirectory);
        Assert.Equal(_directory.Combine(Path.Combine("xdg-data", "hnsqlite")), paths.DataDirectory);
        Assert.Equal(_directory.Combine(Path.Combine("xdg-state", "hnsqlite")), paths.StateDirectory);
    }

    [Fact]
    public void Create_FallsBackToXdgDefaultsUnderHome()
    {
        var home = _directory.Combine("home");

        var paths = Create(new Dictionary<string, string?>(), new HostFolders(false, home, null, null));

        Assert.Equal(Path.Combine(home, ".config", "hnsqlite"), paths.ConfigurationDirectory);
        Assert.Equal(Path.Combine(home, ".local", "share", "hnsqlite"), paths.DataDirectory);
        Assert.Equal(Path.Combine(home, ".local", "state", "hnsqlite"), paths.StateDirectory);
    }

    [Fact]
    public void Create_IgnoresRelativeXdgVariables()
    {
        var home = _directory.Combine("home");
        var variables = new Dictionary<string, string?>
        {
            [HnSqlitePaths.DataHomeVariable] = "relative/data",
            [HnSqlitePaths.ConfigHomeVariable] = "   ",
        };

        var paths = Create(variables, new HostFolders(false, home, null, null));

        Assert.Equal(Path.Combine(home, ".local", "share", "hnsqlite"), paths.DataDirectory);
        Assert.Equal(Path.Combine(home, ".config", "hnsqlite"), paths.ConfigurationDirectory);
    }

    [Fact]
    public void Create_UsesKnownFoldersOnWindows()
    {
        var roaming = _directory.Combine("roaming");
        var local = _directory.Combine("local");

        var paths = Create(new Dictionary<string, string?>(), new HostFolders(true, _directory.Combine("home"), roaming, local));

        Assert.Equal(Path.Combine(roaming, "hnsqlite"), paths.ConfigurationDirectory);
        Assert.Equal(Path.Combine(local, "hnsqlite"), paths.DataDirectory);
        Assert.Equal(Path.Combine(local, "hnsqlite"), paths.StateDirectory);
    }

    [Fact]
    public void Create_PrefersXdgVariablesOverWindowsKnownFolders()
    {
        var variables = new Dictionary<string, string?>
        {
            [HnSqlitePaths.DataHomeVariable] = _directory.Combine("xdg-data"),
        };

        var paths = Create(variables, new HostFolders(true, null, _directory.Combine("roaming"), _directory.Combine("local")));

        Assert.Equal(_directory.Combine(Path.Combine("xdg-data", "hnsqlite")), paths.DataDirectory);
    }

    [Fact]
    public void Create_WithoutHomeOrVariables_HasNoStandardFolders()
    {
        var paths = Create(new Dictionary<string, string?>(), new HostFolders(false, null, null, null));

        Assert.Null(paths.ConfigurationDirectory);
        Assert.Null(paths.DataDirectory);
        Assert.Null(paths.StateDirectory);
        Assert.Empty(paths.GetUserConfigurationFiles("Production"));
    }

    [Fact]
    public void Create_DoesNotTouchTheFileSystem()
    {
        var home = _directory.Combine("home");

        Create(new Dictionary<string, string?>(), new HostFolders(false, home, null, null));

        Assert.False(Directory.Exists(home));
    }

    [Fact]
    public void GetUserConfigurationFiles_ListsBaseAndEnvironmentFiles()
    {
        var paths = TestPaths.Create(_directory);

        var files = paths.GetUserConfigurationFiles("Staging");

        Assert.Equal(
            new[]
            {
                Path.Combine(paths.ConfigurationDirectory!, "appsettings.json"),
                Path.Combine(paths.ConfigurationDirectory!, "appsettings.Staging.json"),
            },
            files);
    }

    [Fact]
    public void ResolveDataFile_CreatesTheStandardFolder()
    {
        var paths = TestPaths.Create(_directory);

        var resolved = paths.ResolveDataFile("hackernews.sqlite");

        Assert.Equal(PathLocation.Standard, resolved.Location);
        Assert.Equal(Path.Combine(paths.DataDirectory!, "hackernews.sqlite"), resolved.FullPath);
        Assert.True(Directory.Exists(paths.DataDirectory));
        Assert.Empty(Directory.GetFiles(paths.DataDirectory!));
    }

    [Fact]
    public void ResolveDataFile_KeepsRelativeSubfolders()
    {
        var paths = TestPaths.Create(_directory);

        var resolved = paths.ResolveDataFile(Path.Combine("archives", "hn.sqlite"));

        Assert.Equal(Path.Combine(paths.DataDirectory!, "archives", "hn.sqlite"), resolved.FullPath);
        Assert.True(Directory.Exists(Path.Combine(paths.DataDirectory!, "archives")));
    }

    [Fact]
    public void ResolveDataFile_ReturnsAbsolutePathsUnchanged()
    {
        var paths = TestPaths.Create(_directory);
        var absolute = _directory.Combine(Path.Combine("elsewhere", "hn.sqlite"));

        var resolved = paths.ResolveDataFile(absolute);

        Assert.Equal(PathLocation.Explicit, resolved.Location);
        Assert.Equal(absolute, resolved.FullPath);
        Assert.False(Directory.Exists(paths.DataDirectory));
        Assert.False(Directory.Exists(_directory.Combine("elsewhere")));
    }

    [Fact]
    public void ResolveDataFile_ExpandsTheHomeDirectory()
    {
        var paths = TestPaths.Create(_directory);

        var resolved = paths.ResolveDataFile("~/archive/hn.sqlite");

        Assert.Equal(PathLocation.Explicit, resolved.Location);
        Assert.Equal(Path.GetFullPath(Path.Combine(paths.Home!, "archive", "hn.sqlite")), resolved.FullPath);
    }

    [Fact]
    public void ResolveDataFile_FallsBackToTheApplicationFolderWhenTheStandardFolderIsNotWritable()
    {
        var blocker = TestPaths.CreateBlockingFile(_directory, "not-a-folder");
        var paths = new HnSqlitePaths(_directory.Combine("app"), _directory.Combine("work"), null, null, Path.Combine(blocker, "hnsqlite"), null);

        var resolved = paths.ResolveDataFile("hackernews.sqlite");

        Assert.Equal(PathLocation.ApplicationDirectory, resolved.Location);
        Assert.Equal(Path.Combine(paths.ApplicationDirectory, "hackernews.sqlite"), resolved.FullPath);
    }

    [Fact]
    public void ResolveDataFile_UsesTheApplicationFolderWhenThereIsNoStandardFolder()
    {
        var paths = new HnSqlitePaths(_directory.Combine("app"), _directory.Combine("work"), null, null, null, null);

        var resolved = paths.ResolveDataFile("hackernews.sqlite");

        Assert.Equal(PathLocation.ApplicationDirectory, resolved.Location);
        Assert.Equal(Path.Combine(paths.ApplicationDirectory, "hackernews.sqlite"), resolved.FullPath);
    }

    [Fact]
    public void ResolveDataFile_PrefersAnExistingDatabaseInTheApplicationFolder()
    {
        var paths = TestPaths.Create(_directory);
        Directory.CreateDirectory(paths.ApplicationDirectory);
        var existing = Path.Combine(paths.ApplicationDirectory, "hackernews.sqlite");
        File.WriteAllText(existing, string.Empty);

        var resolved = paths.ResolveDataFile("hackernews.sqlite");

        Assert.Equal(PathLocation.ApplicationDirectory, resolved.Location);
        Assert.Equal(existing, resolved.FullPath);
    }

    [Fact]
    public void ResolveDataFile_PrefersTheStandardFolderWhenBothHaveADatabase()
    {
        var paths = TestPaths.Create(_directory);
        Directory.CreateDirectory(paths.ApplicationDirectory);
        Directory.CreateDirectory(paths.DataDirectory!);
        File.WriteAllText(Path.Combine(paths.ApplicationDirectory, "hackernews.sqlite"), string.Empty);
        var standard = Path.Combine(paths.DataDirectory!, "hackernews.sqlite");
        File.WriteAllText(standard, string.Empty);

        var resolved = paths.ResolveDataFile("hackernews.sqlite");

        Assert.Equal(PathLocation.Standard, resolved.Location);
        Assert.Equal(standard, resolved.FullPath);
    }

    [Fact]
    public void ResolveDataFile_ThrowsWhenNoFolderIsWritable()
    {
        var blocker = TestPaths.CreateBlockingFile(_directory, "blocker");
        var paths = new HnSqlitePaths(Path.Combine(blocker, "app"), _directory.Combine("work"), null, null, Path.Combine(blocker, "data"), null);

        var exception = Assert.Throws<InvalidOperationException>(() => paths.ResolveDataFile("hackernews.sqlite"));

        Assert.Contains(Path.Combine(blocker, "data"), exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(blocker, "app"), exception.Message, StringComparison.Ordinal);
        Assert.Contains("HnSqlite:DatabasePath", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveDataFile_RejectsEmptyPaths()
    {
        var paths = TestPaths.Create(_directory);

        Assert.Throws<ArgumentException>(() => paths.ResolveDataFile(" "));
    }

    [Fact]
    public void ResolveStateDirectory_CreatesTheStandardFolder()
    {
        var paths = TestPaths.Create(_directory);

        var resolved = paths.ResolveStateDirectory("logs");

        Assert.Equal(PathLocation.Standard, resolved.Location);
        Assert.Equal(Path.Combine(paths.StateDirectory!, "logs"), resolved.FullPath);
        Assert.True(Directory.Exists(resolved.FullPath));
    }

    [Fact]
    public void ResolveStateDirectory_FallsBackToTheApplicationFolder()
    {
        var blocker = TestPaths.CreateBlockingFile(_directory, "state-blocker");
        var paths = new HnSqlitePaths(_directory.Combine("app"), _directory.Combine("work"), null, null, null, Path.Combine(blocker, "hnsqlite"));

        var resolved = paths.ResolveStateDirectory("logs");

        Assert.Equal(PathLocation.ApplicationDirectory, resolved.Location);
        Assert.Equal(Path.Combine(paths.ApplicationDirectory, "logs"), resolved.FullPath);
        Assert.True(Directory.Exists(resolved.FullPath));
    }

    [Fact]
    public void ResolveStateDirectory_ReturnsTheApplicationFolderEvenWhenNothingIsWritable()
    {
        var blocker = TestPaths.CreateBlockingFile(_directory, "everything-blocked");
        var paths = new HnSqlitePaths(Path.Combine(blocker, "app"), _directory.Combine("work"), null, null, null, Path.Combine(blocker, "state"));

        var resolved = paths.ResolveStateDirectory("logs");

        Assert.Equal(PathLocation.ApplicationDirectory, resolved.Location);
        Assert.Equal(Path.Combine(blocker, "app", "logs"), resolved.FullPath);
    }

    [Fact]
    public void TryEnsureWritableDirectory_LeavesNoProbeFileBehind()
    {
        var target = _directory.Combine("probe-target");

        Assert.True(HnSqlitePaths.TryEnsureWritableDirectory(target));
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    [Fact]
    public void TryEnsureWritableDirectory_ReturnsFalseForMissingInput()
    {
        Assert.False(HnSqlitePaths.TryEnsureWritableDirectory(null));
        Assert.False(HnSqlitePaths.TryEnsureWritableDirectory(" "));
    }

    private HnSqlitePaths Create(Dictionary<string, string?> variables, HostFolders folders) =>
        HnSqlitePaths.Create(
            _directory.Combine("app"),
            _directory.Combine("work"),
            name => variables.TryGetValue(name, out var value) ? value : null,
            folders);
}
