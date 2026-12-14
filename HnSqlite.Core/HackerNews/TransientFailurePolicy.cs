using System.Net;

namespace HnSqlite.Core.HackerNews;

public static class TransientFailurePolicy
{
    public static TimeSpan MaximumDelay { get; } = TimeSpan.FromSeconds(30);

    public static bool IsTransient(Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            OperationCanceledException => !cancellationToken.IsCancellationRequested,
            TimeoutException => true,
            HttpRequestException { StatusCode: null } => true,
            HttpRequestException { StatusCode: { } statusCode } => IsTransientStatusCode(statusCode),
            IOException => true,
            _ => false,
        };
    }

    public static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)statusCode >= 500;

    public static TimeSpan GetBackoffDelay(int attempt, TimeSpan baseDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(baseDelay, TimeSpan.Zero);

        var exponent = Math.Min(attempt - 1, 30);
        var milliseconds = baseDelay.TotalMilliseconds * Math.Pow(2d, exponent);
        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, MaximumDelay.TotalMilliseconds));
    }
}
