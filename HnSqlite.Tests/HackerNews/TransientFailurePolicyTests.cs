using System.Net;
using System.Text.Json;
using HnSqlite.Core.HackerNews;

namespace HnSqlite.Tests.HackerNews;

public sealed class TransientFailurePolicyTests
{
    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.GatewayTimeout, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public void HttpStatusCodes_AreClassified(HttpStatusCode statusCode, bool expected)
    {
        var exception = new HttpRequestException("Request failed.", null, statusCode);

        Assert.Equal(expected, TransientFailurePolicy.IsTransient(exception, CancellationToken.None));
        Assert.Equal(expected, TransientFailurePolicy.IsTransientStatusCode(statusCode));
    }

    [Fact]
    public void HttpRequestException_WithoutStatusCode_IsTransient()
    {
        var exception = new HttpRequestException("Connection refused.");

        Assert.True(TransientFailurePolicy.IsTransient(exception, CancellationToken.None));
    }

    [Fact]
    public void Timeout_WhenCallerDidNotCancel_IsTransient()
    {
        var exception = new TaskCanceledException("Timed out.", new TimeoutException());

        Assert.True(TransientFailurePolicy.IsTransient(exception, CancellationToken.None));
    }

    [Fact]
    public void Cancellation_RequestedByCaller_IsNotTransient()
    {
        var canceled = new CancellationToken(canceled: true);

        Assert.False(TransientFailurePolicy.IsTransient(new OperationCanceledException(canceled), canceled));
    }

    [Fact]
    public void TimeoutAndIoExceptions_AreTransient()
    {
        Assert.True(TransientFailurePolicy.IsTransient(new TimeoutException(), CancellationToken.None));
        Assert.True(TransientFailurePolicy.IsTransient(new IOException("Reset."), CancellationToken.None));
    }

    [Fact]
    public void UnrelatedExceptions_AreNotTransient()
    {
        Assert.False(TransientFailurePolicy.IsTransient(new JsonException("Bad payload."), CancellationToken.None));
        Assert.False(TransientFailurePolicy.IsTransient(new InvalidOperationException(), CancellationToken.None));
    }

    [Fact]
    public void NullException_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => TransientFailurePolicy.IsTransient(null!, CancellationToken.None));
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 200)]
    [InlineData(3, 400)]
    [InlineData(4, 800)]
    public void Backoff_DoublesWithEachAttempt(int attempt, int expectedMilliseconds)
    {
        var delay = TransientFailurePolicy.GetBackoffDelay(attempt, TimeSpan.FromMilliseconds(100));

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), delay);
    }

    [Fact]
    public void Backoff_IsCappedAtMaximumDelay()
    {
        var delay = TransientFailurePolicy.GetBackoffDelay(1000, TimeSpan.FromSeconds(1));

        Assert.Equal(TransientFailurePolicy.MaximumDelay, delay);
    }

    [Fact]
    public void Backoff_WithZeroBaseDelay_IsZero()
    {
        Assert.Equal(TimeSpan.Zero, TransientFailurePolicy.GetBackoffDelay(5, TimeSpan.Zero));
    }

    [Fact]
    public void Backoff_RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TransientFailurePolicy.GetBackoffDelay(0, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TransientFailurePolicy.GetBackoffDelay(1, TimeSpan.FromSeconds(-1)));
    }
}
