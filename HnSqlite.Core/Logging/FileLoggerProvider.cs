using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HnSqlite.Core.Logging;

[ProviderAlias("File")]
public sealed class FileLoggerProvider : ILoggerProvider
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(10);

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly FileLoggingOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Channel<FileLogEntry> _channel;
    private readonly Task _writerTask;
    private StreamWriter? _writer;
    private DateOnly _currentDate;
    private int _currentSequence;
    private long _currentLength;
    private int _disposed;

    public FileLoggerProvider(IOptions<FileLoggingOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options.Value;
        _timeProvider = timeProvider;
        LogDirectory = Path.GetFullPath(_options.Directory);
        _channel = Channel.CreateBounded<FileLogEntry>(new BoundedChannelOptions(_options.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false,
        });
        _writerTask = _options.Enabled ? Task.Run(ProcessQueueAsync) : Task.CompletedTask;
    }

    public string LogDirectory { get; }

    internal bool IsAcceptingEntries => _options.Enabled && Volatile.Read(ref _disposed) == 0;

    public ILogger CreateLogger(string categoryName)
    {
        ArgumentNullException.ThrowIfNull(categoryName);
        return new FileLogger(categoryName, this);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _channel.Writer.TryComplete();

        try
        {
            _writerTask.Wait(ShutdownTimeout);
        }
        catch (AggregateException exception)
        {
            Console.Error.WriteLine($"HnSqlite file logging stopped with an error: {exception.GetBaseException().Message}");
        }
    }

    internal DateTimeOffset GetUtcNow() => _timeProvider.GetUtcNow();

    internal void Enqueue(FileLogEntry entry)
    {
        if (IsAcceptingEntries)
        {
            _channel.Writer.TryWrite(entry);
        }
    }

    private async Task ProcessQueueAsync()
    {
        var reader = _channel.Reader;

        try
        {
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (reader.TryRead(out var entry))
                {
                    Write(entry);
                }

                FlushQuietly();
            }
        }
        finally
        {
            CloseWriter();
        }
    }

    private void Write(FileLogEntry entry)
    {
        try
        {
            var text = FileLogFormatter.Format(entry);
            var byteCount = Utf8WithoutBom.GetByteCount(text);
            var writer = GetWriter(DateOnly.FromDateTime(entry.Timestamp.UtcDateTime), byteCount);
            writer.Write(text);
            _currentLength += byteCount;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"HnSqlite could not write to the log file: {exception.Message}");
            CloseWriter();
        }
    }

    private StreamWriter GetWriter(DateOnly date, int byteCount)
    {
        if (_writer is not null && date == _currentDate)
        {
            if (_currentLength == 0 || _currentLength + byteCount <= _options.FileSizeLimitBytes)
            {
                return _writer;
            }

            return OpenWriter(date, _currentSequence + 1);
        }

        var sequence = FileLogNaming.FindHighestSequence(LogDirectory, date);
        var writer = OpenWriter(date, sequence);
        if (_currentLength > 0 && _currentLength + byteCount > _options.FileSizeLimitBytes)
        {
            writer = OpenWriter(date, sequence + 1);
        }

        return writer;
    }

    private StreamWriter OpenWriter(DateOnly date, int sequence)
    {
        CloseWriter();
        Directory.CreateDirectory(LogDirectory);

        var path = Path.Combine(LogDirectory, FileLogNaming.GetFileName(date, sequence));
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

        _writer = new StreamWriter(stream, Utf8WithoutBom);
        _currentDate = date;
        _currentSequence = sequence;
        _currentLength = stream.Length;

        ApplyRetention();
        return _writer;
    }

    private void ApplyRetention()
    {
        var names = Directory.EnumerateFiles(LogDirectory, FileLogNaming.SearchPattern).Select(static path => Path.GetFileName(path)).OfType<string>();

        foreach (var name in FileLogNaming.SelectFilesToDelete(names, _options.RetainedFileCountLimit))
        {
            try
            {
                File.Delete(Path.Combine(LogDirectory, name));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"HnSqlite could not delete old log file {name}: {exception.Message}");
            }
        }
    }

    private void FlushQuietly()
    {
        try
        {
            _writer?.Flush();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"HnSqlite could not flush the log file: {exception.Message}");
            CloseWriter();
        }
    }

    private void CloseWriter()
    {
        var writer = _writer;
        _writer = null;
        _currentLength = 0;

        try
        {
            writer?.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"HnSqlite could not close the log file: {exception.Message}");
        }
    }
}
