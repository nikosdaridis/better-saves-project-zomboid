using System.Globalization;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;

namespace BetterSaves.Watching;

internal enum BackupRemoval
{
    /// <summary>
    /// Every backup of the save is in the Recycle Bin.
    /// </summary>
    Done,

    /// <summary>
    /// Some are in the Recycle Bin, and the others are where they were.
    /// </summary>
    Partial,

    /// <summary>
    /// The Recycle Bin took none of them.
    /// </summary>
    Refused,

    /// <summary>
    /// The save is there or is being put back, so its backups were left alone.
    /// </summary>
    SaveExists,

    /// <summary>
    /// There was nothing to remove.
    /// </summary>
    NoBackups
}

/// <summary>
/// Only a game that was deleted on the game's own Load screen loses its backups by itself.
/// </summary>
internal sealed class GoneSaveBackups(
    BetterSavesPaths paths,
    BetterSavesOptions options,
    WatcherTimings timings,
    BackupRepository repository,
    SaveRestorer restorer,
    IRecycleBin recycleBin,
    TimeProvider timeProvider,
    IBetterSavesLog log)
{
    /// <summary>
    /// It lies beside the backups and holds when their countdown began, or nothing while there is none.
    /// </summary>
    internal const string MARK_FILE_NAME = "deleted-in-game.txt";

    private const string MARK_TIME_FORMAT = "O";
    private const string LOG_TIME_FORMAT = "yyyy-MM-dd HH:mm";

    private static readonly TimeSpan STORE_LOCK_TIMEOUT = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Returns whether the save counts as deleted now, which it does not while it is there or has no backups.
    /// </summary>
    public bool NoteDeletedInGame(SaveIdentity identity)
    {
        if (!IsGone(identity) || repository.ListBackups(identity) is not { Count: > 0 } backups)
        {
            return false;
        }

        // Written over an older mark too, since a game that came back and was deleted again gets the whole time anew.
        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        WriteMark(identity, options.DeleteBackupsOfDeletedGames ? nowUtc : null);
        log.Info($"{identity} was deleted in the game. {DescribeFuture(backups, nowUtc)}");
        return true;
    }

    /// <summary>
    /// Returns whether the list for the game has to be written anew.
    /// </summary>
    public bool LookAfter()
    {
        bool hasChanged = false;

        foreach (SaveIdentity identity in repository.ListBackupFolders())
        {
            try
            {
                hasChanged |= LookAfter(identity);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
            {
                log.Warning($"The backups of the deleted game {identity} could not be looked after: {exception.Message}");
            }
        }

        return hasChanged;
    }

    /// <summary>
    /// The listings must come save after save, each save's newest first.
    /// </summary>
    public void Describe(List<BackupListing> listings)
    {
        SaveIdentity? currentSave = null;

        for (int index = 0; index < listings.Count; index++)
        {
            BackupDescriptor newestBackup = listings[index].Backup;

            if (currentSave == newestBackup.Identity)
            {
                continue;
            }

            currentSave = newestBackup.Identity;

            if (IsGone(newestBackup.Identity))
            {
                listings[index] = listings[index] with { Absence = DescribeAbsence(newestBackup) };
            }
        }
    }

    public BackupRemoval MoveToRecycleBin(SaveIdentity identity)
    {
        using CrossProcessLock storeLock = CrossProcessLock.Acquire(BackupRepository.STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);

        if (!IsGone(identity))
        {
            return BackupRemoval.SaveExists;
        }

        List<BackupDescriptor> backups = repository.ListBackups(identity);

        if (backups.Count == 0)
        {
            return BackupRemoval.NoBackups;
        }

        try
        {
            recycleBin.Move([.. backups.Select(static backup => backup.FilePath)]);
        }
        catch (IOException exception)
        {
            log.Warning($"The backups of {identity} could not all be moved to the Recycle Bin. {exception.Message}");
        }

        int remainingCount = repository.ListBackups(identity).Count;
        log.Info($"{backups.Count - remainingCount} of the {backups.Count} backup(s) of {identity} went to the Recycle Bin, as asked in the game.");

        if (remainingCount > 0)
        {
            return remainingCount < backups.Count ? BackupRemoval.Partial : BackupRemoval.Refused;
        }

        RemoveMarkAndFolder(identity);
        return BackupRemoval.Done;
    }

    private bool LookAfter(SaveIdentity identity)
    {
        string markFilePath = GetMarkFilePath(identity);

        if (!File.Exists(markFilePath))
        {
            return false;
        }

        if (Directory.Exists(paths.GetSaveDirectoryPath(identity)))
        {
            File.Delete(markFilePath);
            log.Info($"{identity} is back, so its backups stay.");
            return true;
        }

        if (!IsGone(identity))
        {
            return false;
        }

        DateTimeOffset? countdownStartUtc = ReadMark(markFilePath);

        if (!options.DeleteBackupsOfDeletedGames)
        {
            if (countdownStartUtc is null)
            {
                return false;
            }

            // Without this, turning the option on again could delete the backups at once.
            WriteMark(identity, countdownStartUtc: null);
            return true;
        }

        if (countdownStartUtc is null)
        {
            WriteMark(identity, timeProvider.GetUtcNow());
            return true;
        }

        List<BackupDescriptor> backups = repository.ListBackups(identity);

        if (backups.Count == 0)
        {
            RemoveMarkAndFolder(identity);
            return false;
        }

        if (timeProvider.GetUtcNow() < GetDeletionTime(countdownStartUtc.Value, backups[0]))
        {
            return false;
        }

        DeleteForGood(identity);
        return true;
    }

    private void DeleteForGood(SaveIdentity identity)
    {
        using CrossProcessLock storeLock = CrossProcessLock.Acquire(BackupRepository.STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);

        // A restore may have begun while this waited for the lock.
        if (!IsGone(identity))
        {
            return;
        }

        int deletedCount = repository.DeleteBackups(identity);
        log.Info($"Deleted {deletedCount} backup(s) of {identity}, {timings.DeletedGameBackupLifetime.TotalDays:0} days after the game was deleted.");

        if (repository.ListBackups(identity).Count == 0)
        {
            RemoveMarkAndFolder(identity);
        }
    }

    private void RemoveMarkAndFolder(SaveIdentity identity)
    {
        string backupDirectoryPath = paths.GetBackupDirectoryPath(identity);

        try
        {
            File.Delete(GetMarkFilePath(identity));

            // Whatever else lies there is the player's own.
            if (!Directory.EnumerateFileSystemEntries(backupDirectoryPath).Any())
            {
                Directory.Delete(backupDirectoryPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Warning($"{backupDirectoryPath} holds no backups any more and could not be removed: {exception.Message}");
        }
    }

    // Without the folder of the saves nobody can tell which ones are gone.
    private bool IsGone(SaveIdentity identity) =>
        Directory.Exists(paths.SavesRootPath)
        && !Directory.Exists(paths.GetSaveDirectoryPath(identity))
        && !restorer.IsBeingRestored(identity);

    private SaveAbsence DescribeAbsence(BackupDescriptor newestBackup)
    {
        string markFilePath = GetMarkFilePath(newestBackup.Identity);

        if (!File.Exists(markFilePath))
        {
            return new SaveAbsence(WasDeletedInGame: false, BackupsDeletedUtc: null);
        }

        try
        {
            DateTimeOffset? countdownStartUtc = ReadMark(markFilePath);
            return new SaveAbsence(WasDeletedInGame: true, countdownStartUtc is null ? null : GetDeletionTime(countdownStartUtc.Value, newestBackup));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The game must get the list of the other saves all the same.
            return new SaveAbsence(WasDeletedInGame: true, BackupsDeletedUtc: null);
        }
    }

    private string DescribeFuture(List<BackupDescriptor> backups, DateTimeOffset nowUtc)
    {
        if (!options.DeleteBackupsOfDeletedGames)
        {
            return $"Its {backups.Count} backup(s) stay.";
        }

        DateTimeOffset deletionTime = TimeZoneInfo.ConvertTime(GetDeletionTime(nowUtc, backups[0]), timeProvider.LocalTimeZone);
        return $"Its {backups.Count} backup(s) are deleted on {deletionTime.ToString(LOG_TIME_FORMAT, CultureInfo.InvariantCulture)}.";
    }

    /// <summary>
    /// Counted from the newest backup when the mark is older, or a clock that was wrong for a while would cut the time short.
    /// </summary>
    private DateTimeOffset GetDeletionTime(DateTimeOffset countdownStartUtc, BackupDescriptor newestBackup)
    {
        DateTimeOffset newestBackupUtc = new(newestBackup.WrittenUtc, TimeSpan.Zero);
        return (countdownStartUtc > newestBackupUtc ? countdownStartUtc : newestBackupUtc) + timings.DeletedGameBackupLifetime;
    }

    private void WriteMark(SaveIdentity identity, DateTimeOffset? countdownStartUtc) =>
        File.WriteAllText(GetMarkFilePath(identity), countdownStartUtc?.ToString(MARK_TIME_FORMAT, CultureInfo.InvariantCulture) ?? string.Empty);

    /// <summary>
    /// Returns <see langword="null"/> also for a time that is still to come or cannot be read, so its countdown begins anew.
    /// </summary>
    private DateTimeOffset? ReadMark(string markFilePath) =>
        DateTimeOffset.TryParseExact(File.ReadAllText(markFilePath).Trim(), MARK_TIME_FORMAT, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset countdownStartUtc)
        && countdownStartUtc <= timeProvider.GetUtcNow()
            ? countdownStartUtc
            : null;

    private string GetMarkFilePath(SaveIdentity identity) => Path.Combine(paths.GetBackupDirectoryPath(identity), MARK_FILE_NAME);
}
