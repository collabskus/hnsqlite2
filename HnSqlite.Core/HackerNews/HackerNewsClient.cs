using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HnSqlite.Core.Configuration;
using HnSqlite.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.HackerNews;

public sealed class HackerNewsClient(
    [FromKeyedServices(HackerNewsClient.HttpClientKey)] HttpClient httpClient,
    IOptions<HnSqliteOptions> options,
    TimeProvider timeProvider,
    ILogger<HackerNewsClient> logger)
{
    public const string HttpClientKey = "HnSqlite.HackerNews";

    public const string ProductName = "HnSqlite";

    private static readonly Uri MaxItemUri = new("maxitem.json", UriKind.Relative);

    public Task<long> GetMaxItemIdAsync(CancellationToken cancellationToken) =>
        ExecuteWithRetryAsync(
            "maxitem",
            static (client, token) => client.GetFromJsonAsync(MaxItemUri, HackerNewsJsonContext.Default.Int64, token),
            cancellationToken);

    public Task<HackerNewsItem?> GetItemAsync(long id, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id);

        var uri = GetItemUri(id);
        return ExecuteWithRetryAsync(
            uri.OriginalString,
            (client, token) => client.GetFromJsonAsync(uri, HackerNewsJsonContext.Default.HackerNewsItem, token),
            cancellationToken);
    }

    public static Uri GetItemUri(long id) =>
        new(string.Create(CultureInfo.InvariantCulture, $"item/{id}.json"), UriKind.Relative);

    public static HttpClient CreateHttpClient(HnSqliteOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            AutomaticDecompression = DecompressionMethods.All,
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = settings.BaseAddress,
            Timeout = settings.RequestTimeout,
        };

        var version = typeof(HackerNewsClient).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(ProductName, version));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private async Task<T> ExecuteWithRetryAsync<T>(
        string operation,
        Func<HttpClient, CancellationToken, Task<T>> request,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await request(httpClient, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt <= settings.MaxRequestRetries && TransientFailurePolicy.IsTransient(exception, cancellationToken))
            {
                var delay = TransientFailurePolicy.GetBackoffDelay(attempt, settings.RetryBaseDelay);
                logger.TransientRequestFailure(operation, attempt, delay, exception);
                await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
