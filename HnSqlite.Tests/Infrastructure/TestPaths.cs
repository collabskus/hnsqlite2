using HnSqlite.Core.Paths;

namespace HnSqlite.Tests.Infrastructure;

public static class TestPaths
{
    public static HnSqlitePaths Create(TemporaryDirectory directory) =>
        new(
            directory.Combine("app"),
            directory.Combine("work"),
            directory.Combine("home"),
            directory.Combine(Path.Combine("config", HnSqlitePaths.ApplicationFolderName)),
            directory.Combine(Path.Combine("data", HnSqlitePaths.ApplicationFolderName)),
            directory.Combine(Path.Combine("state", HnSqlitePaths.ApplicationFolderName)));

    public static string CreateBlockingFile(TemporaryDirectory directory, string name)
    {
        var path = directory.Combine(name);
        File.WriteAllText(path, "this file stands where a folder is expected");
        return path;
    }
}
