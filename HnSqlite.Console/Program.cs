using HnSqlite.Console;
using HnSqlite.Core.DependencyInjection;
using HnSqlite.Core.Ingestion;
using HnSqlite.Core.Paths;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

if (args is ["--version"] or ["-v"])
{
    Console.WriteLine($"{ApplicationInfo.Name} {ApplicationInfo.Version}");
    return 0;
}

if (args is ["--help"] or ["-h"] or ["-?"])
{
    Console.WriteLine(ApplicationInfo.Usage);
    return 0;
}

var showPaths = args is ["--paths", ..];
var hostArgs = showPaths ? args[1..] : args;
var paths = HnSqlitePaths.FromEnvironment();

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = hostArgs,
    ContentRootPath = paths.ApplicationDirectory,
});

foreach (var file in paths.GetUserConfigurationFiles(builder.Environment.EnvironmentName))
{
    builder.Configuration.AddJsonFile(file, optional: true, reloadOnChange: false);
}

builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(hostArgs);

builder.Services.AddSingleton(paths);
builder.Services.AddSystemd();
builder.Services.AddWindowsService(options => options.ServiceName = ApplicationInfo.Name);
builder.Services.AddHnSqlite(builder.Configuration);
builder.Logging.AddHnSqliteFileLogging(builder.Configuration);

using var host = builder.Build();

if (showPaths)
{
    try
    {
        PathReport.Write(Console.Out, host.Services, paths, builder.Environment.EnvironmentName);
        return 0;
    }
    catch (Exception exception) when (exception is InvalidOperationException or OptionsValidationException)
    {
        Console.Error.WriteLine($"{ApplicationInfo.Name}: {exception.Message}");
        return 1;
    }
}

try
{
    await host.StartAsync();
}
catch (Exception exception) when (exception is not OperationCanceledException)
{
    Console.Error.WriteLine($"{ApplicationInfo.Name} failed to start: {exception.Message}");
    return 1;
}

await host.WaitForShutdownAsync();

var worker = host.Services.GetServices<IHostedService>().OfType<IngestionWorker>().FirstOrDefault();
return worker?.ExecuteTask is { IsFaulted: true } ? 1 : 0;
