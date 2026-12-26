using System.Globalization;

namespace BetterSaves.Infrastructure;

public interface IBetterSavesLog
{
    void Info(string message);

    void Warning(string message);

    void Error(string message, Exception? exception = null);
}

public sealed class NullLog : IBetterSavesLog
{
    public static NullLog Instance { get; } = new();

    private NullLog()
    {
    }

    public void Info(string message)
    {
    }

    public void Warning(string message)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}

public sealed class FileLog : IBetterSavesLog
{
    private const string FILE_DATE_FORMAT = "yyyy-MM-dd";
    private const string LINE_TIME_FORMAT = "yyyy-MM-dd HH:mm:ss.fff";
    private const string LOG_FILE_EXTENSION = ".log";

    internal const string INFO_LEVEL = "INFO ";
    internal const string WARNING_LEVEL = "WARN ";
    internal const string ERROR_LEVEL = "ERROR";

    private readonly Lock _writeLock = new();
    private readonly string _logDirectoryPath;
    private readonly string _fileNamePrefix;
    private readonly TimeProvider _timeProvider;

    public FileLog(string logDirectoryPath, string fileNamePrefix, TimeProvider timeProvider)
    {
        _logDirectoryPath = logDirectoryPath;
        _fileNamePrefix = fileNamePrefix;
        _timeProvider = timeProvider;
        Directory.CreateDirectory(logDirectoryPath);
    }

    public void Info(string message) => Write(INFO_LEVEL, message);

    public void Warning(string message) => Write(WARNING_LEVEL, message);

    public void Error(string message, Exception? exception = null) => Write(ERROR_LEVEL, Describe(message, exception));

    internal static string Describe(string message, Exception? exception) =>
        exception is null ? message : $"{message} {exception.GetType().Name}: {exception.Message}";

    public void DeleteOldFiles(int retentionDays)
    {
        DateTime oldestKeptUtc = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);

        try
        {
            foreach (string logFilePath in Directory.EnumerateFiles(_logDirectoryPath, $"{_fileNamePrefix}-*{LOG_FILE_EXTENSION}"))
            {
                if (File.GetLastWriteTimeUtc(logFilePath) < oldestKeptUtc)
                {
                    File.Delete(logFilePath);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Warning($"Old log files could not be removed: {exception.Message}");
        }
    }

    private void Write(string level, string message)
    {
        DateTime localNow = _timeProvider.GetLocalNow().DateTime;
        string logFilePath = Path.Combine(
            _logDirectoryPath,
            $"{_fileNamePrefix}-{localNow.ToString(FILE_DATE_FORMAT, CultureInfo.InvariantCulture)}{LOG_FILE_EXTENSION}");
        string line = $"{localNow.ToString(LINE_TIME_FORMAT, CultureInfo.InvariantCulture)} {level} {message}{Environment.NewLine}";

        lock (_writeLock)
        {
            try
            {
                File.AppendAllText(logFilePath, line);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A failed log write must never stop the watcher.
            }
        }
    }
}
