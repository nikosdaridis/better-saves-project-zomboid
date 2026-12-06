using System.Text.Json;
using BetterSaves.Configuration;

namespace BetterSaves.Watching;

public sealed record WatcherStatus
{
    public int WatcherProcessId { get; init; }

    public string? WatcherVersion { get; init; }

    public DateTimeOffset WatcherStartedUtc { get; init; }

    /// <summary>
    /// A live watcher rewrites the file at least once a minute.
    /// </summary>
    public DateTimeOffset UpdatedUtc { get; init; }

    public bool IsGameRunning { get; init; }

    /// <summary>
    /// The save the mod reports as loaded.
    /// </summary>
    public string? ModSave { get; init; }

    public bool IsModActive { get; init; }

    public string? ModVersion { get; init; }

    public int BackupIntervalSeconds { get; init; }

    public int MaxBackupCount { get; init; }

    public string? LastBackupSave { get; init; }

    public string? LastBackupFile { get; init; }

    public DateTimeOffset? LastBackupUtc { get; init; }

    public long? LastBackupBytes { get; init; }

    public long? LastFullSaveDurationMilliseconds { get; init; }

    public string? LastError { get; init; }

    public DateTimeOffset? LastErrorUtc { get; init; }

    /// <summary>
    /// Counted since this watcher started.
    /// </summary>
    public int BackupsMadeCount { get; init; }

    /// <summary>
    /// Counted since this watcher started.
    /// </summary>
    public int BackupsFailedCount { get; init; }
}

public static class WatcherStatusStore
{
    public static WatcherStatus? TryRead(string statusFilePath)
    {
        try
        {
            using FileStream statusFile = new(statusFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(statusFile, BetterSavesJsonContext.Default.WatcherStatus);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static bool TryWrite(string statusFilePath, WatcherStatus status)
    {
        try
        {
            byte[] statusBytes = JsonSerializer.SerializeToUtf8Bytes(status, BetterSavesJsonContext.Default.WatcherStatus);

            using FileStream statusFile = new(statusFilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            statusFile.Write(statusBytes);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
