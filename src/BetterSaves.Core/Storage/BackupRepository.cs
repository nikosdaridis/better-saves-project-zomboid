using System.Diagnostics;
using System.Text.Json;
using BetterSaves.Capture;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;

namespace BetterSaves.Storage;

/// <summary>
/// It remembers what it read from the archives, so one instance must not be used by two threads at once.
/// </summary>
public sealed class BackupRepository(BetterSavesPaths paths, BetterSavesOptions options, IBetterSavesLog log, TimeProvider timeProvider)
{
    public const string STORE_LOCK_PURPOSE = "BackupStore";

    private const int ARCHIVE_BUFFER_BYTES = 1024 * 1024;
    private const long MINIMUM_FREE_BYTES = 256L * 1024 * 1024;
    private const int FREE_SPACE_BACKUP_MULTIPLE = 2;

    private static readonly TimeSpan STORE_LOCK_TIMEOUT = TimeSpan.FromMinutes(2);
    private static readonly SaveCaptureSettings CAPTURE_SETTINGS = new();

    private readonly SaveCapturer _capturer = new(CAPTURE_SETTINGS);
    private readonly Dictionary<SaveIdentity, ReuseSource> _reuseSourceMap = [];
    private readonly Dictionary<string, GameSnapshotInfo?> _gameByFilePathMap = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the finished backups, newest first.
    /// </summary>
    public List<BackupDescriptor> ListBackups(SaveIdentity identity)
    {
        List<BackupDescriptor> backups = [];
        string backupDirectoryPath = paths.GetBackupDirectoryPath(identity);

        if (!Directory.Exists(backupDirectoryPath))
        {
            return backups;
        }

        foreach (FileInfo backupFile in new DirectoryInfo(backupDirectoryPath).EnumerateFiles($"*{BackupNaming.BACKUP_FILE_EXTENSION}"))
        {
            if (BackupNaming.TryParseFileName(backupFile.Name, out DateTime createdLocal, out BackupKind kind, out SaveCompleteness completeness))
            {
                backups.Add(new BackupDescriptor
                {
                    FilePath = backupFile.FullName,
                    Identity = identity,
                    CreatedLocal = createdLocal,
                    Kind = kind,
                    Completeness = completeness,
                    SizeBytes = backupFile.Length,
                    WrittenUtc = backupFile.LastWriteTimeUtc
                });
            }
        }

        // Two backups of one second go by when they were written, since their names order them only when the rest of each name is the same.
        backups.Sort(static (leftBackup, rightBackup) =>
        {
            int timeOrder = rightBackup.CreatedLocal.CompareTo(leftBackup.CreatedLocal);

            if (timeOrder != 0)
            {
                return timeOrder;
            }

            int writtenOrder = rightBackup.WrittenUtc.CompareTo(leftBackup.WrittenUtc);
            return writtenOrder != 0 ? writtenOrder : string.CompareOrdinal(rightBackup.FilePath, leftBackup.FilePath);
        });

        return backups;
    }

    public List<SaveIdentity> ListSavesWithBackups()
    {
        List<SaveIdentity> saves = [];

        foreach (SaveIdentity identity in ListBackupFolders())
        {
            if (ListBackups(identity).Count > 0)
            {
                saves.Add(identity);
            }
        }

        return saves;
    }

    /// <summary>
    /// Returns the finished backups save after save in name order, each save's newest first.
    /// </summary>
    public List<BackupDescriptor> ListAllBackups()
    {
        List<BackupDescriptor> backups = [];

        foreach (SaveIdentity identity in ListBackupFolders())
        {
            backups.AddRange(ListBackups(identity));
        }

        return backups;
    }

    /// <summary>
    /// Also deletes the backups that retention no longer keeps, but leaves everything as it was when <paramref name="describeOnceCopied"/> throws.
    /// </summary>
    public BackupDescriptor CreateBackup(
        SaveIdentity identity,
        BackupKind kind,
        SaveCompleteness completeness,
        GameSnapshotInfo? game,
        CancellationToken cancellationToken,
        Func<GameSnapshotInfo?, GameSnapshotInfo?>? describeOnceCopied = null) =>
        CreateBackupOf(paths.GetSaveDirectoryPath(identity), identity, kind, completeness, game, cancellationToken, describeOnceCopied);

    internal BackupDescriptor CreateBackupOf(
        string saveDirectoryPath,
        SaveIdentity identity,
        BackupKind kind,
        SaveCompleteness completeness,
        GameSnapshotInfo? game,
        CancellationToken cancellationToken,
        Func<GameSnapshotInfo?, GameSnapshotInfo?>? describeOnceCopied = null)
    {
        if (!Directory.Exists(saveDirectoryPath))
        {
            throw new DirectoryNotFoundException($"The save {identity} does not exist at {saveDirectoryPath}.");
        }

        string backupDirectoryPath = paths.GetBackupDirectoryPath(identity);
        Directory.CreateDirectory(backupDirectoryPath);

        using CrossProcessLock storeLock = CrossProcessLock.Acquire(STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);

        EnsureFreeSpace(identity, backupDirectoryPath);

        long startedTimestamp = Stopwatch.GetTimestamp();
        DateTimeOffset createdUtc = timeProvider.GetUtcNow();

        // The file name keeps only the second, and a new backup must describe itself as a later listing will.
        DateTime createdLocal = TruncateToSecond(TimeZoneInfo.ConvertTime(createdUtc, timeProvider.LocalTimeZone).DateTime);
        string finalFilePath = FindFreeFilePath(backupDirectoryPath, createdLocal, kind, completeness);
        string partialFilePath = finalFilePath + BackupNaming.PARTIAL_FILE_SUFFIX;

        try
        {
            ReuseSource? reuseSource = FindReuseSource(identity);
            CaptureResult captureResult;
            GameSnapshotInfo? recordedGame;

            try
            {
                (captureResult, recordedGame) = WriteArchive(identity, kind, completeness, game, describeOnceCopied, createdUtc, saveDirectoryPath, partialFilePath, reuseSource, cancellationToken);
            }
            catch (ReuseSourceException exception) when (reuseSource is not null)
            {
                log.Warning($"Backup of {identity}: {Path.GetFileName(reuseSource.ArchivePath)} could not lend its unchanged files, so every file is read this time. {exception.Message}");
                _reuseSourceMap.Remove(identity);
                (captureResult, recordedGame) = WriteArchive(identity, kind, completeness, game, describeOnceCopied, createdUtc, saveDirectoryPath, partialFilePath, reuseSource: null, cancellationToken);
            }

            BackupVerification verification = BackupVerifier.VerifyNewArchive(partialFilePath, captureResult, cancellationToken);

            if (!verification.IsValid)
            {
                _reuseSourceMap.Remove(identity);
                throw new InvalidDataException($"The new backup did not pass its own check and was discarded. {verification.Problem}");
            }

            File.Move(partialFilePath, finalFilePath);

            // Built the way a listing builds it, so it equals what a later listing returns.
            FileInfo finalFile = new(finalFilePath);
            BackupDescriptor newBackup = new()
            {
                FilePath = finalFilePath,
                Identity = identity,
                CreatedLocal = createdLocal,
                Kind = kind,
                Completeness = completeness,
                SizeBytes = finalFile.Length,
                WrittenUtc = finalFile.LastWriteTimeUtc
            };

            _reuseSourceMap[identity] = new ReuseSource(finalFilePath, finalFile.Length, finalFile.LastWriteTimeUtc, captureResult.Index);
            _gameByFilePathMap[finalFilePath] = recordedGame;

            log.Info(
                $"Backup of {identity}: {newBackup.FileName}, {captureResult.FileCount} files ({captureResult.ReadFileCount} read, {captureResult.ReusedFileCount} taken packed from the backup before), "
                + $"{captureResult.TotalBytes} bytes packed into {newBackup.SizeBytes}, {(long)captureResult.Duration.TotalMilliseconds} ms to copy and "
                + $"{(long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds} ms in all, {captureResult.ChangedDuringCaptureCount} changed during the copy.");

            DeleteBackupsPastRetention(identity);
            return newBackup;
        }
        catch (Exception)
        {
            TryDeleteFile(partialFilePath);
            throw;
        }
    }

    /// <summary>
    /// Returns how many it deleted, as one that a program has open stays.
    /// </summary>
    internal int DeleteBackups(SaveIdentity identity)
    {
        int deletedCount = 0;

        foreach (BackupDescriptor backup in ListBackups(identity))
        {
            if (TryDeleteFile(backup.FilePath))
            {
                deletedCount++;
            }
        }

        return deletedCount;
    }

    public int DeleteUnfinishedBackups()
    {
        if (!Directory.Exists(paths.BackupRootPath))
        {
            return 0;
        }

        // Holding the lock proves that no other process is writing one of these files right now.
        using CrossProcessLock storeLock = CrossProcessLock.Acquire(STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);
        int deletedCount = 0;

        foreach (string partialFilePath in Directory.EnumerateFiles(paths.BackupRootPath, $"*{BackupNaming.PARTIAL_FILE_SUFFIX}", SearchOption.AllDirectories))
        {
            if (TryDeleteFile(partialFilePath))
            {
                deletedCount++;
            }
        }

        return deletedCount;
    }

    /// <summary>
    /// Also returns the saves whose folder holds no backup.
    /// </summary>
    internal List<SaveIdentity> ListBackupFolders()
    {
        List<SaveIdentity> saves = [];

        if (!Directory.Exists(paths.BackupRootPath))
        {
            return saves;
        }

        foreach (string gameModeDirectoryPath in Directory.EnumerateDirectories(paths.BackupRootPath))
        {
            foreach (string saveBackupDirectoryPath in Directory.EnumerateDirectories(gameModeDirectoryPath))
            {
                if (SaveIdentity.TryCreate(Path.GetFileName(gameModeDirectoryPath), Path.GetFileName(saveBackupDirectoryPath), out SaveIdentity identity))
                {
                    saves.Add(identity);
                }
            }
        }

        // File systems list folders in an order of their own, so a fixed one keeps two listings alike.
        saves.Sort(static (leftSave, rightSave) => string.Compare(leftSave.ToString(), rightSave.ToString(), StringComparison.OrdinalIgnoreCase));
        return saves;
    }

    private (CaptureResult CaptureResult, GameSnapshotInfo? RecordedGame) WriteArchive(
        SaveIdentity identity,
        BackupKind kind,
        SaveCompleteness completeness,
        GameSnapshotInfo? game,
        Func<GameSnapshotInfo?, GameSnapshotInfo?>? describeOnceCopied,
        DateTimeOffset createdUtc,
        string saveDirectoryPath,
        string partialFilePath,
        ReuseSource? reuseSource,
        CancellationToken cancellationToken)
    {
        using FileStream partialFile = new(partialFilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, ARCHIVE_BUFFER_BYTES);
        using ArchiveWriter archiveWriter = new(partialFile, CAPTURE_SETTINGS.CompressionLevel);
        CaptureResult captureResult = _capturer.Capture(saveDirectoryPath, archiveWriter, reuseSource, cancellationToken);
        GameSnapshotInfo? recordedGame = RememberBite(identity, describeOnceCopied is null ? game : describeOnceCopied(game));

        BackupManifest manifest = new()
        {
            FormatVersion = BackupManifest.CURRENT_FORMAT_VERSION,
            ToolVersion = ToolVersion.Text,
            GameMode = identity.GameMode,
            SaveName = identity.SaveName,
            Kind = kind,
            Completeness = completeness,
            CreatedUtc = createdUtc,
            CaptureDurationMilliseconds = (long)captureResult.Duration.TotalMilliseconds,
            FileCount = captureResult.FileCount,
            TotalBytes = captureResult.TotalBytes,
            ReusedFileCount = captureResult.ReusedFileCount,
            ChangedDuringCaptureCount = captureResult.ChangedDuringCaptureCount,
            ContentDigest = captureResult.ContentDigest,
            Game = recordedGame
        };

        archiveWriter.WriteMetadata(ArchiveIndex.ARCHIVE_ENTRY_NAME, captureResult.Index.ToBytes(), createdUtc.UtcTicks);
        archiveWriter.WriteMetadata(
            BackupManifest.ARCHIVE_ENTRY_NAME,
            JsonSerializer.SerializeToUtf8Bytes(manifest, BetterSavesJsonContext.Default.BackupManifest),
            createdUtc.UtcTicks);
        archiveWriter.Finish();

        // The archive must be on the disk, not only in the system cache, before it gets its final name.
        partialFile.Flush(flushToDisk: true);
        return (captureResult, recordedGame);
    }

    private ReuseSource? FindReuseSource(SaveIdentity identity)
    {
        List<BackupDescriptor> backups = ListBackups(identity);

        if (backups.Count == 0)
        {
            _reuseSourceMap.Remove(identity);
            return null;
        }

        BackupDescriptor newestBackup = backups[0];

        if (_reuseSourceMap.TryGetValue(identity, out ReuseSource? keptSource)
            && keptSource.Describes(newestBackup.FilePath, newestBackup.SizeBytes, newestBackup.WrittenUtc))
        {
            return keptSource;
        }

        _reuseSourceMap.Remove(identity);

        try
        {
            ReuseSource? loadedSource = ReuseSource.TryLoad(newestBackup.FilePath);

            if (loadedSource is not null)
            {
                _reuseSourceMap[identity] = loadedSource;
            }

            return loadedSource;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            log.Warning($"Backup of {identity}: the index of {newestBackup.FileName} cannot be read, so every file is read this time. {exception.Message}");
            return null;
        }
    }

    private void DeleteBackupsPastRetention(SaveIdentity identity)
    {
        foreach (BackupDescriptor expiredBackup in RetentionPolicy.SelectBackupsToDelete(ListBackups(identity), options, backup => ReadGame(backup)?.Infection is not null))
        {
            if (TryDeleteFile(expiredBackup.FilePath))
            {
                log.Info($"Removed old backup {expiredBackup.FileName} of {identity}.");
            }
        }
    }

    /// <summary>
    /// The wound of a bite can heal before its infection kills, and then the mod sees only the infection.
    /// </summary>
    private GameSnapshotInfo? RememberBite(SaveIdentity identity, GameSnapshotInfo? game)
    {
        if (game is not { Infection: CharacterInfection.Hidden }
            || ListBackups(identity) is not [BackupDescriptor newestBackup, ..]
            || ReadGame(newestBackup) is not { Infection: CharacterInfection.Bite } previousGame)
        {
            return game;
        }

        // With fewer hours survived it is a new character or an earlier state, which that bite says nothing about.
        return previousGame.HoursSurvived <= game.HoursSurvived ? game with { Infection = CharacterInfection.Bite } : game;
    }

    private GameSnapshotInfo? ReadGame(BackupDescriptor backup)
    {
        if (_gameByFilePathMap.TryGetValue(backup.FilePath, out GameSnapshotInfo? knownGame))
        {
            return knownGame;
        }

        // An archive that cannot be read now is tried again the next time.
        if (BackupVerifier.TryReadManifest(backup.FilePath) is not BackupManifest manifest)
        {
            return null;
        }

        _gameByFilePathMap[backup.FilePath] = manifest.Game;
        return manifest.Game;
    }

    private void EnsureFreeSpace(SaveIdentity identity, string backupDirectoryPath)
    {
        long availableBytes;

        try
        {
            string? driveRoot = Path.GetPathRoot(Path.GetFullPath(backupDirectoryPath));

            if (string.IsNullOrEmpty(driveRoot))
            {
                return;
            }

            availableBytes = new DriveInfo(driveRoot).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // A network share has no drive to ask, and the write itself reports a full disk.
            return;
        }

        List<BackupDescriptor> existingBackups = ListBackups(identity);
        long newestBackupBytes = existingBackups.Count > 0 ? existingBackups[0].SizeBytes : 0;
        long requiredBytes = MINIMUM_FREE_BYTES + (newestBackupBytes * FREE_SPACE_BACKUP_MULTIPLE);

        if (availableBytes < requiredBytes)
        {
            throw new IOException($"Not enough free disk space for a backup: {availableBytes / (1024 * 1024)} MB free, {requiredBytes / (1024 * 1024)} MB needed.");
        }
    }

    private static DateTime TruncateToSecond(DateTime time) =>
        new(time.Ticks - (time.Ticks % TimeSpan.TicksPerSecond), time.Kind);

    private static string FindFreeFilePath(string backupDirectoryPath, DateTime createdLocal, BackupKind kind, SaveCompleteness completeness)
    {
        int sequenceNumber = 1;

        while (true)
        {
            string candidateFilePath = Path.Combine(backupDirectoryPath, BackupNaming.BuildFileName(createdLocal, kind, completeness, sequenceNumber));

            if (!File.Exists(candidateFilePath) && !File.Exists(candidateFilePath + BackupNaming.PARTIAL_FILE_SUFFIX))
            {
                return candidateFilePath;
            }

            sequenceNumber++;
        }
    }

    private bool TryDeleteFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return false;
            }

            File.Delete(filePath);
            _gameByFilePathMap.Remove(filePath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Warning($"{filePath} could not be deleted: {exception.Message}");
            return false;
        }
    }
}
