using HnSqlite.Core.Logging;
using HnSqlite.Core.Paths;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.DependencyInjection;

public static class FileLoggingBuilderExtensions
{
    public static ILoggingBuilder AddHnSqliteFileLogging(this ILoggingBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        builder.Services
            .AddOptions<FileLoggingOptions>()
            .Bind(configuration.GetSection(FileLoggingOptions.SectionName))
            .ValidateOnStart();

        builder.Services.TryAddSingleton<HnSqlitePaths>(static _ => HnSqlitePaths.FromEnvironment());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<FileLoggingOptions>, FileLoggingOptionsPathResolver>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FileLoggingOptions>, FileLoggingOptionsValidator>());
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, FileLoggerProvider>());

        return builder;
    }
}
