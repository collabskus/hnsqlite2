namespace HnSqlite.Core.Paths;

public sealed record HostFolders(bool IsWindows, string? Home, string? RoamingAppData, string? LocalAppData)
{
    public static HostFolders Current { get; } = new(
        OperatingSystem.IsWindows(),
        GetFolder(Environment.SpecialFolder.UserProfile),
        GetFolder(Environment.SpecialFolder.ApplicationData),
        GetFolder(Environment.SpecialFolder.LocalApplicationData));

    private static string? GetFolder(Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
