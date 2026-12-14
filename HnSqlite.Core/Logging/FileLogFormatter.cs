using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace HnSqlite.Core.Logging;

public static class FileLogFormatter
{
    public const string Separator = " | ";

    public static string Format(FileLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var builder = new StringBuilder(entry.Message.Length + entry.Category.Length + 64);
        builder.Append(entry.Timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        builder.Append(Separator);
        builder.Append(GetLevelText(entry.Level));
        builder.Append(Separator);
        builder.Append(entry.Category);
        builder.Append(Separator);
        builder.Append(entry.Message);

        if (entry.Exception is not null)
        {
            builder.Append(Environment.NewLine);
            builder.Append(entry.Exception);
        }

        builder.Append(Environment.NewLine);
        return builder.ToString();
    }

    public static string GetLevelText(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRCE",
        LogLevel.Debug => "DBUG",
        LogLevel.Information => "INFO",
        LogLevel.Warning => "WARN",
        LogLevel.Error => "FAIL",
        LogLevel.Critical => "CRIT",
        _ => "NONE",
    };
}
