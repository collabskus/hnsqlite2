using Microsoft.Data.Sqlite;

namespace HnSqlite.Tests.Infrastructure;

public static class Eventually
{
    public static async Task<bool> SucceedsAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateAsync(condition))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }

        return await EvaluateAsync(condition);
    }

    private static async Task<bool> EvaluateAsync(Func<Task<bool>> condition)
    {
        try
        {
            return await condition();
        }
        catch (SqliteException)
        {
            return false;
        }
    }
}
