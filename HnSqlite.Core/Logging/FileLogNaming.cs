using System.Globalization;

namespace HnSqlite.Core.Logging;

public static class FileLogNaming
{
    public const string Prefix = "logs-";

    public const string Extension = ".txt";

    public const string SearchPattern = Prefix + "*" + Extension;

    private const string DateFormat = "yyyy-MM-dd";

    public static string GetFileName(DateOnly date, int sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);

        return sequence == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Prefix}{date:yyyy-MM-dd}{Extension}")
            : string.Create(CultureInfo.InvariantCulture, $"{Prefix}{date:yyyy-MM-dd}.{sequence}{Extension}");
    }

    public static bool TryParse(string fileName, out DateOnly date, out int sequence)
    {
        date = default;
        sequence = 0;

        if (string.IsNullOrEmpty(fileName)
            || !fileName.StartsWith(Prefix, StringComparison.Ordinal)
            || !fileName.EndsWith(Extension, StringComparison.Ordinal))
        {
            return false;
        }

        var core = fileName.AsSpan(Prefix.Length, fileName.Length - Prefix.Length - Extension.Length);
        if (core.Length < DateFormat.Length
            || !DateOnly.TryParseExact(core[..DateFormat.Length], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            date = default;
            return false;
        }

        var remainder = core[DateFormat.Length..];
        if (remainder.IsEmpty)
        {
            return true;
        }

        if (remainder[0] != '.'
            || !int.TryParse(remainder[1..], NumberStyles.None, CultureInfo.InvariantCulture, out sequence)
            || sequence < 1)
        {
            date = default;
            sequence = 0;
            return false;
        }

        return true;
    }

    public static int FindHighestSequence(string directory, DateOnly date)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);

        if (!System.IO.Directory.Exists(directory))
        {
            return 0;
        }

        var highest = 0;
        foreach (var path in System.IO.Directory.EnumerateFiles(directory, SearchPattern))
        {
            if (TryParse(Path.GetFileName(path), out var fileDate, out var sequence) && fileDate == date && sequence > highest)
            {
                highest = sequence;
            }
        }

        return highest;
    }

    public static IReadOnlyList<string> SelectFilesToDelete(IEnumerable<string> fileNames, int retainedFileCountLimit)
    {
        ArgumentNullException.ThrowIfNull(fileNames);
        ArgumentOutOfRangeException.ThrowIfLessThan(retainedFileCountLimit, 1);

        var parsed = new List<(string Name, DateOnly Date, int Sequence)>();
        foreach (var name in fileNames)
        {
            if (TryParse(name, out var date, out var sequence))
            {
                parsed.Add((name, date, sequence));
            }
        }

        return parsed
            .OrderByDescending(static file => file.Date)
            .ThenByDescending(static file => file.Sequence)
            .Skip(retainedFileCountLimit)
            .Select(static file => file.Name)
            .ToArray();
    }
}
