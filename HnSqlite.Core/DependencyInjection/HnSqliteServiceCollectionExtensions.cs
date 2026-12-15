using HnSqlite.Core.Configuration;
using HnSqlite.Core.Diagnostics;
using HnSqlite.Core.HackerNews;
using HnSqlite.Core.Ingestion;
using HnSqlite.Core.Paths;
using HnSqlite.Core.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.DependencyInjection;

public static class HnSqliteServiceCollectionExtensions
{
    public static IServiceCollection AddHnSqlite(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<HnSqliteOptions>()
            .Bind(configuration.GetSection(HnSqliteOptions.SectionName))
            .ValidateOnStart();

        services.TryAddSingleton<HnSqlitePaths>(static _ => HnSqlitePaths.FromEnvironment());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<HnSqliteOptions>, HnSqliteOptionsPathResolver>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<HnSqliteOptions>, HnSqliteOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddKeyedSingleton<HttpClient>(
            HackerNewsClient.HttpClientKey,
            static (provider, _) => HackerNewsClient.CreateHttpClient(provider.GetRequiredService<IOptions<HnSqliteOptions>>().Value));
        services.TryAddSingleton<HackerNewsClient>();
        services.TryAddSingleton<ItemStore>();
        services.TryAddSingleton<ItemIngestor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, StartupReporter>());
        services.AddHostedService<IngestionWorker>();

        return services;
    }
}
