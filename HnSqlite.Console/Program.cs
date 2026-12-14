using HnSqlite.Core.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Services.AddSystemd();
builder.Services.AddWindowsService(options => options.ServiceName = "HnSqlite");
builder.Services.AddHnSqlite(builder.Configuration);
builder.Logging.AddHnSqliteFileLogging(builder.Configuration);

using var host = builder.Build();
await host.RunAsync();
