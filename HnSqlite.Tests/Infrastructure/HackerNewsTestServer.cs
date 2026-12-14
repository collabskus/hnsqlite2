using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HnSqlite.Tests.Infrastructure;

public sealed class HackerNewsTestServer : IAsyncDisposable
{
    public const string MaxItemPath = "/v0/maxitem.json";

    private const string ItemPathPrefix = "/v0/item/";

    private const string JsonSuffix = ".json";

    private readonly ConcurrentDictionary<long, string> _items = new();
    private readonly ConcurrentDictionary<string, int> _transientFailures = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HttpStatusCode> _statusOverrides = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _requestCounts = new(StringComparer.Ordinal);
    private WebApplication? _application;
    private long _maxItemId;
    private long _responseDelayTicks;

    private HackerNewsTestServer()
    {
    }

    public Uri BaseAddress { get; private set; } = TestSettings.UnusedBaseAddress;

    public long MaxItemId
    {
        get => Interlocked.Read(ref _maxItemId);
        set => Interlocked.Exchange(ref _maxItemId, value);
    }

    public TimeSpan ResponseDelay
    {
        get => TimeSpan.FromTicks(Interlocked.Read(ref _responseDelayTicks));
        set => Interlocked.Exchange(ref _responseDelayTicks, value.Ticks);
    }

    public static string ItemPath(long id) =>
        string.Create(CultureInfo.InvariantCulture, $"{ItemPathPrefix}{id}{JsonSuffix}");

    public static async Task<HackerNewsTestServer> StartAsync(CancellationToken cancellationToken)
    {
        var server = new HackerNewsTestServer();

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));

        var application = builder.Build();
        ((IApplicationBuilder)application).Run(server.HandleAsync);
        await application.StartAsync(cancellationToken);

        var address = application.Services
            .GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>()!
            .Addresses
            .First();

        server._application = application;
        server.BaseAddress = new Uri(new Uri(address), "/v0/");
        return server;
    }

    public void SetItem(long id, string json) => _items[id] = json;

    public void SetStories(long firstId, long lastId)
    {
        for (var id = firstId; id <= lastId; id++)
        {
            SetItem(id, SampleItems.Story(id));
        }
    }

    public void RemoveItem(long id) => _items.TryRemove(id, out _);

    public void FailTransiently(string path, int times) => _transientFailures[path] = times;

    public void SetStatus(string path, HttpStatusCode statusCode) => _statusOverrides[path] = statusCode;

    public void ClearStatus(string path) => _statusOverrides.TryRemove(path, out _);

    public int GetRequestCount(string path) => _requestCounts.TryGetValue(path, out var count) ? count : 0;

    public async ValueTask DisposeAsync()
    {
        if (_application is null)
        {
            return;
        }

        try
        {
            await _application.StopAsync(CancellationToken.None);
        }
        finally
        {
            await _application.DisposeAsync();
        }
    }

    private async Task HandleAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        _requestCounts.AddOrUpdate(path, 1, static (_, count) => count + 1);

        var delay = ResponseDelay;
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, context.RequestAborted);
        }

        if (TryConsumeTransientFailure(path))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        if (_statusOverrides.TryGetValue(path, out var statusCode))
        {
            context.Response.StatusCode = (int)statusCode;
            return;
        }

        string body;
        if (string.Equals(path, MaxItemPath, StringComparison.Ordinal))
        {
            body = MaxItemId.ToString(CultureInfo.InvariantCulture);
        }
        else if (TryParseItemId(path, out var id))
        {
            body = _items.TryGetValue(id, out var json) ? json : "null";
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(body, context.RequestAborted);
    }

    private bool TryConsumeTransientFailure(string path)
    {
        while (_transientFailures.TryGetValue(path, out var remaining) && remaining > 0)
        {
            if (_transientFailures.TryUpdate(path, remaining - 1, remaining))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseItemId(string path, out long id)
    {
        id = 0;

        if (!path.StartsWith(ItemPathPrefix, StringComparison.Ordinal) || !path.EndsWith(JsonSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var value = path.AsSpan(ItemPathPrefix.Length, path.Length - ItemPathPrefix.Length - JsonSuffix.Length);
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }
}
