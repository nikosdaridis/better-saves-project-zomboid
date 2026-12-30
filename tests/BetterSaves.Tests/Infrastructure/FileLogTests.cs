using BetterSaves.Infrastructure;

namespace BetterSaves.Tests.Infrastructure;

public sealed class FileLogTests : IDisposable
{
    private const string FILE_NAME_PREFIX = "watcher";
    private const int KEPT_DAYS = 14;

    private readonly TestWorkspace _workspace = new();
    private readonly SettableClock _clock = new();
    private readonly FileLog _log;

    public FileLogTests() => _log = new FileLog(_workspace.Paths.LogDirectoryPath, FILE_NAME_PREFIX, _clock);

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void EachMessageIsALineInTheFileOfItsDay()
    {
        _log.Info("Started.");
        _log.Warning("Slow.");
        _clock.Now += TimeSpan.FromMinutes(1);
        _log.Error("Failed.", new IOException("The disk is full."));
        _log.Error("Stopped.");

        Assert.Equal(["2027-01-10 23:59:30.000 INFO  Started.", "2027-01-10 23:59:30.000 WARN  Slow."], File.ReadAllLines(LogFile("2027-01-10")));
        Assert.Equal(["2027-01-11 00:00:30.000 ERROR Failed. IOException: The disk is full.", "2027-01-11 00:00:30.000 ERROR Stopped."], File.ReadAllLines(LogFile("2027-01-11")));
    }

    [Fact]
    public void OnlyFilesOfThisLogThatAreTooOldAreDeleted()
    {
        WriteFile("watcher-2026-12-20.log", daysOld: KEPT_DAYS + 1);
        WriteFile("watcher-2027-01-02.log", daysOld: KEPT_DAYS - 1);
        WriteFile("installer-2026-12-20.log", daysOld: KEPT_DAYS + 1);
        WriteFile("watcher-notes.txt", daysOld: KEPT_DAYS + 1);

        _log.DeleteOldFiles(KEPT_DAYS);

        Assert.Equal(
            ["installer-2026-12-20.log", "watcher-2027-01-02.log", "watcher-notes.txt"],
            Directory.EnumerateFiles(_workspace.Paths.LogDirectoryPath).Select(static filePath => Path.GetFileName(filePath)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AFileThatAnotherProgramHoldsStopsNothing()
    {
        string oldFilePath = WriteFile("watcher-2026-12-20.log", daysOld: KEPT_DAYS + 1);

        using (new FileStream(oldFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _log.DeleteOldFiles(KEPT_DAYS);
        }

        Assert.True(File.Exists(oldFilePath));
        Assert.Contains("WARN  Old log files could not be removed", Assert.Single(File.ReadAllLines(LogFile("2027-01-10"))), StringComparison.Ordinal);

        using (new FileStream(LogFile("2027-01-10"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _log.Info("Lost.");
        }

        _log.Info("Written again.");
        Assert.EndsWith("INFO  Written again.", File.ReadAllLines(LogFile("2027-01-10"))[^1], StringComparison.Ordinal);
    }

    private string LogFile(string dateText) => Path.Combine(_workspace.Paths.LogDirectoryPath, $"{FILE_NAME_PREFIX}-{dateText}.log");

    private string WriteFile(string fileName, int daysOld)
    {
        string filePath = Path.Combine(_workspace.Paths.LogDirectoryPath, fileName);
        File.WriteAllText(filePath, "An old line.");
        File.SetLastWriteTimeUtc(filePath, _clock.Now.UtcDateTime.AddDays(-daysOld));
        return filePath;
    }

    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 10, 23, 59, 30, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
