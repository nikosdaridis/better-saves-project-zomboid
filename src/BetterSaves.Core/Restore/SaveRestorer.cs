using System.Diagnostics;
using System.Globalization;
using BetterSaves.Capture;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Storage;

namespace BetterSaves.Restore;

public sealed record RestoreResult
{
    public required BackupDescriptor RestoredBackup { get; init; }

    /// <summary>
    /// Null when there was no save to keep, or when it could not be packed and waits in <see cref="UnpackedPreviousStatePath"/>.
    /// </summary>
    public BackupDescriptor? SafetyBackup { get; init; }

    public string? UnpackedPreviousStatePath { get; init; }

    public required int FileCount { get; init; }
}

public enum RestoreActivity
{
    None,
    UnderWay,

    /// <summary>
    /// The save is still in staging, where the game does not find it, and no program is at work on it any more.
    /// </summary>
    CutOff
}

/// <summary>
/// The save and any staged restore are unchanged, so the call can be repeated once the game lets go.
/// </summary>
public sealed class SaveInUseException : IOException
{
    public SaveInUseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Whoever staged it must either put it in place and keep the replaced save, or discard it.
/// </summary>
public sealed class StagedRestore
{
    private readonly CrossProcessLock _stagingLock;
    private bool _isReleased;

    internal StagedRestore(BackupDescriptor backup, string stagingDirectoryPath, CrossProcessLock stagingLock)
    {
        Backup = backup;
        StagingDirectoryPath = stagingDirectoryPath;
        _stagingLock = stagingLock;
    }

    public BackupDescriptor Backup { get; }

    public int FileCount { get; internal set; }

    public long ByteCount { get; internal set; }

    /// <summary>
    /// Counts only what was unpacked while staging, the whole backup or the files that differed.
    /// </summary>
    public int UnpackedFileCount { get; internal set; }

    public long UnpackedByteCount { get; internal set; }

    public bool RewritesInPlace => Patch is not null;

    public TimeSpan OpenDuration { get; internal set; }

    public TimeSpan UnpackDuration { get; internal set; }

    public BackupDescriptor? SafetyBackup { get; internal set; }

    public TimeSpan SafetyBackupDuration { get; internal set; }

    public int WrittenFileCount { get; internal set; }

    public int RemovedFileCount { get; internal set; }

    public int KeptFileCount { get; internal set; }

    public TimeSpan RewriteDuration { get; internal set; }

    public string StagingDirectoryPath { get; }

    internal RestorePatch? Patch { get; set; }

    internal string RestoredDirectoryPath => Path.Combine(StagingDirectoryPath, SaveRestorer.RESTORED_DIRECTORY_NAME);

    internal string PreviousDirectoryPath => Path.Combine(StagingDirectoryPath, SaveRestorer.PREVIOUS_DIRECTORY_NAME);

    internal string JournalFilePath => Path.Combine(StagingDirectoryPath, SavePatcher.JOURNAL_FILE_NAME);

    /// <summary>
    /// It must run on the thread that staged the restore, which holds the staging lock.
    /// </summary>
    internal void Release()
    {
        if (_isReleased)
        {
            return;
        }

        _isReleased = true;
        Patch?.Dispose();
        _stagingLock.Dispose();
    }
}

/// <summary>
/// It reports the percent on the calling thread.
/// </summary>
public sealed class SaveRestorer(BetterSavesPaths paths, BackupRepository repository, IBetterSavesLog log)
{
    internal const string RESTORED_DIRECTORY_NAME = "restored";
    internal const string PREVIOUS_DIRECTORY_NAME = "previous";

    private const string MARKER_FILE_NAME = "restore.txt";
    private const string STAGING_NAME_FORMAT = "yyyyMMdd-HHmmss-fff";
    private const string STAGING_LOCK_PURPOSE = "RestoreStaging";

    private static readonly TimeSpan STORE_LOCK_TIMEOUT = TimeSpan.FromMinutes(2);

    // The watcher tries again and again while a save cannot be brought back, and the log needs to say so only once.
    private readonly HashSet<(string StagingDirectoryPath, string Message)> _loggedRecoverySet = [];

    /// <summary>
    /// Only tests set it.
    /// </summary>
    internal int UnpackWriterCount { get; init; } = BackupUnpacker.WRITER_COUNT;

    /// <summary>
    /// Only tests set it, to cut a rewrite off halfway.
    /// </summary>
    internal Action<int>? AfterRewriteChange { get; init; }

    public RestoreResult Restore(BackupDescriptor backup, CancellationToken cancellationToken) =>
        Restore(backup, reportPercent: null, cancellationToken);

    public RestoreResult Restore(BackupDescriptor backup, Action<int>? reportPercent, CancellationToken cancellationToken)
    {
        StagedRestore stagedRestore = Stage(backup, reportPercent, cancellationToken);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            PutInPlace(stagedRestore, game: null, cancellationToken);
        }
        catch (Exception)
        {
            Discard(stagedRestore);
            throw;
        }

        try
        {
            BackupDescriptor? safetyBackup = KeepReplacedSave(stagedRestore, game: null, cancellationToken);

            return new RestoreResult { RestoredBackup = backup, SafetyBackup = safetyBackup, FileCount = stagedRestore.FileCount };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException)
        {
            // The restore is done and the replaced save is whole, only not packed, so it stays and the next look at interrupted restores packs it.
            log.Error($"The save that {backup.FileName} replaced could not be packed into a safety backup. It is kept in {stagedRestore.PreviousDirectoryPath}.", exception);

            return new RestoreResult
            {
                RestoredBackup = backup,
                UnpackedPreviousStatePath = stagedRestore.PreviousDirectoryPath,
                FileCount = stagedRestore.FileCount
            };
        }
    }

    public StagedRestore Stage(BackupDescriptor backup, CancellationToken cancellationToken) =>
        Stage(backup, reportPercent: null, cancellationToken);

    public StagedRestore Stage(BackupDescriptor backup, Action<int>? reportPercent, CancellationToken cancellationToken)
    {
        long openStartedTimestamp = Stopwatch.GetTimestamp();

        BackupManifest manifest = BackupVerifier.TryReadManifest(backup.FilePath)
            ?? throw new InvalidDataException($"{backup.FileName} is damaged and was not restored. It cannot be read, or it has no manifest.");

        StagedRestore stagedRestore = ClaimStagingDirectory(backup);

        try
        {
            Directory.CreateDirectory(stagedRestore.RestoredDirectoryPath);

            // The marker names the save the staging folder belongs to, should the swap be cut off halfway.
            File.WriteAllText(Path.Combine(stagedRestore.StagingDirectoryPath, MARKER_FILE_NAME), backup.Identity.ToString());

            RestorePatch? patch = RestorePatch.TryOpen(backup.FilePath, manifest, out string fullUnpackReason);
            stagedRestore.Patch = patch;
            stagedRestore.FileCount = manifest.FileCount;
            stagedRestore.ByteCount = manifest.TotalBytes;
            stagedRestore.OpenDuration = Stopwatch.GetElapsedTime(openStartedTimestamp);
            long unpackStartedTimestamp = Stopwatch.GetTimestamp();

            if (patch is null)
            {
                log.Info($"{backup.FileName} is unpacked whole: {fullUnpackReason}.");
                UnpackedBackup unpackedBackup = UnpackAndCheck(backup, stagedRestore.RestoredDirectoryPath, manifest, reportPercent, cancellationToken);
                stagedRestore.UnpackedFileCount = unpackedBackup.FileCount;
                stagedRestore.UnpackedByteCount = unpackedBackup.ByteCount;
            }
            else
            {
                // The files that differ now are unpacked while the game still has the save, and what it writes on its way out follows later.
                SavePatchPlan plan = patch.Plan(SaveFileCatalog.ListFolder(paths.GetSaveDirectoryPath(backup.Identity)));
                UnpackedFiles unpackedFiles = UnpackMissing(backup, patch, plan, stagedRestore.RestoredDirectoryPath, reportPercent, cancellationToken);
                stagedRestore.UnpackedFileCount = unpackedFiles.FileCount;
                stagedRestore.UnpackedByteCount = unpackedFiles.ByteCount;
            }

            stagedRestore.UnpackDuration = Stopwatch.GetElapsedTime(unpackStartedTimestamp);

            log.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"Unpacked {backup.FileName} for {backup.Identity}: {stagedRestore.UnpackedFileCount} of its {stagedRestore.FileCount} files, {stagedRestore.UnpackedByteCount} bytes. Opening the archive took {(long)stagedRestore.OpenDuration.TotalMilliseconds} ms, {(patch is null ? "unpacking and checking it" : "comparing it with the save and unpacking what differs")} {(long)stagedRestore.UnpackDuration.TotalMilliseconds} ms with {UnpackWriterCount} writers."));

            return stagedRestore;
        }
        catch (Exception)
        {
            Discard(stagedRestore);
            throw;
        }
    }

    public void PutInPlace(StagedRestore stagedRestore, GameSnapshotInfo? game, CancellationToken cancellationToken) =>
        TryPutInPlace(stagedRestore, game, static () => true, cancellationToken);

    /// <summary>
    /// <paramref name="isStillWanted"/> is asked once the backups are locked, since whoever asked may have stopped waiting by then.
    /// </summary>
    public bool TryPutInPlace(StagedRestore stagedRestore, GameSnapshotInfo? game, Func<bool> isStillWanted, CancellationToken cancellationToken)
    {
        SaveIdentity identity = stagedRestore.Backup.Identity;
        string saveDirectoryPath = paths.GetSaveDirectoryPath(identity);

        // A backup that is being written reads the save's files, and the lock waits for it to end.
        using CrossProcessLock storeLock = CrossProcessLock.Acquire(BackupRepository.STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);

        if (!isStillWanted())
        {
            return false;
        }

        if (stagedRestore.Patch is RestorePatch patch)
        {
            RewriteSave(stagedRestore, patch, saveDirectoryPath, game, cancellationToken);
        }
        else
        {
            SwapSave(stagedRestore, saveDirectoryPath);
        }

        log.Info($"Restored {identity} from {stagedRestore.Backup.FileName}.");
        return true;
    }

    public BackupDescriptor? KeepReplacedSave(StagedRestore stagedRestore, GameSnapshotInfo? game, CancellationToken cancellationToken)
    {
        try
        {
            BackupDescriptor? safetyBackup = stagedRestore.SafetyBackup ?? PackReplacedSave(stagedRestore, game, cancellationToken);

            log.Info($"The state of {stagedRestore.Backup.Identity} before the restore is kept as {safetyBackup?.FileName ?? "nothing, there was no save"}.");
            TryDeleteDirectory(stagedRestore.StagingDirectoryPath);
            TryDeleteStagingRootIfEmpty();

            return safetyBackup;
        }
        finally
        {
            stagedRestore.Release();
        }
    }

    public void Discard(StagedRestore stagedRestore)
    {
        // Whatever failed, a save that was renamed away is only removed from staging when it is back where it belongs.
        if (!Directory.Exists(stagedRestore.PreviousDirectoryPath))
        {
            TryDeleteDirectory(stagedRestore.StagingDirectoryPath);
            TryDeleteStagingRootIfEmpty();
        }

        stagedRestore.Release();
    }

    /// <summary>
    /// True also for a restore that was cut off, since staging may then hold the only copy of the save.
    /// </summary>
    public bool IsBeingRestored(SaveIdentity identity)
    {
        foreach (string stagingDirectoryPath in ListStagingDirectories())
        {
            if (TryReadMarker(stagingDirectoryPath, out SaveIdentity stagedIdentity) && stagedIdentity == identity)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Looks at the restores of every program. One that was cut off comes before one that is under way.
    /// </summary>
    public RestoreActivity FindActivity()
    {
        RestoreActivity activity = RestoreActivity.None;

        foreach (string stagingDirectoryPath in ListStagingDirectories())
        {
            if (CrossProcessLock.IsHeld(STAGING_LOCK_PURPOSE, stagingDirectoryPath))
            {
                activity = RestoreActivity.UnderWay;
            }
            else if (Directory.Exists(Path.Combine(stagingDirectoryPath, PREVIOUS_DIRECTORY_NAME))
                && TryReadMarker(stagingDirectoryPath, out SaveIdentity identity)
                && !Directory.Exists(paths.GetSaveDirectoryPath(identity)))
            {
                return RestoreActivity.CutOff;
            }
        }

        return activity;
    }

    /// <summary>
    /// Returns a line for each staging folder that held a save, and none for one that held only an unpacked backup.
    /// </summary>
    public List<string> RecoverInterruptedRestores()
    {
        List<string> messages = [];

        if (!Directory.Exists(paths.RestoreStagingRootPath))
        {
            return messages;
        }

        using CrossProcessLock storeLock = CrossProcessLock.Acquire(BackupRepository.STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);

        foreach (string stagingDirectoryPath in ListStagingDirectories())
        {
            // A restore that still waits for the game to let go of its save owns its folder.
            if (CrossProcessLock.IsHeld(STAGING_LOCK_PURPOSE, stagingDirectoryPath))
            {
                continue;
            }

            string previousDirectoryPath = Path.Combine(stagingDirectoryPath, PREVIOUS_DIRECTORY_NAME);

            if (Directory.Exists(previousDirectoryPath) && TryReadMarker(stagingDirectoryPath, out SaveIdentity identity))
            {
                string message = RecoverSave(identity, stagingDirectoryPath, previousDirectoryPath);
                messages.Add(message);

                if (_loggedRecoverySet.Add((stagingDirectoryPath, message)))
                {
                    log.Warning(message);
                }
            }

            if (!Directory.Exists(previousDirectoryPath))
            {
                TryDeleteDirectory(stagingDirectoryPath);
            }
        }

        TryDeleteStagingRootIfEmpty();

        return messages;
    }

    private string[] ListStagingDirectories()
    {
        try
        {
            return Directory.Exists(paths.RestoreStagingRootPath) ? Directory.GetDirectories(paths.RestoreStagingRootPath) : [];
        }
        catch (DirectoryNotFoundException)
        {
            // Another program has finished the last restore in it at this very moment.
            return [];
        }
    }

    private static bool TryReadMarker(string stagingDirectoryPath, out SaveIdentity identity)
    {
        identity = default;
        string markerFilePath = Path.Combine(stagingDirectoryPath, MARKER_FILE_NAME);

        return File.Exists(markerFilePath) && SaveIdentity.TryParse(File.ReadAllText(markerFilePath), out identity);
    }

    private void RewriteSave(StagedRestore stagedRestore, RestorePatch patch, string saveDirectoryPath, GameSnapshotInfo? game, CancellationToken cancellationToken)
    {
        SaveIdentity identity = stagedRestore.Backup.Identity;
        string previousDirectoryPath = stagedRestore.PreviousDirectoryPath;
        string restoredDirectoryPath = stagedRestore.RestoredDirectoryPath;

        if (!Directory.Exists(saveDirectoryPath))
        {
            PutWholeBackupInPlace(stagedRestore, patch, saveDirectoryPath, cancellationToken);
            return;
        }

        MoveCurrentSaveAway(identity, saveDirectoryPath, previousDirectoryPath);
        SavePatchPlan plan;

        try
        {
            plan = patch.Plan(SaveFileCatalog.ListFolder(previousDirectoryPath));
            UnpackMissing(stagedRestore.Backup, patch, plan, restoredDirectoryPath, reportPercent: null, cancellationToken);
            patch.DropUnneeded(plan, restoredDirectoryPath);

            long safetyStartedTimestamp = Stopwatch.GetTimestamp();
            BackupDescriptor safetyBackup = repository.CreateBackupOf(previousDirectoryPath, identity, BackupKind.PreRestore, SaveCompleteness.Closed, game, cancellationToken);
            stagedRestore.SafetyBackupDuration = Stopwatch.GetElapsedTime(safetyStartedTimestamp);

            SavePatcher.WriteJournal(stagedRestore.JournalFilePath, safetyBackup.FileName, plan.Steps);
            stagedRestore.SafetyBackup = safetyBackup;
        }
        catch (Exception)
        {
            // The save has not changed yet, so it goes back as it was, and without a journal nobody finishes what was given up.
            TryDeleteFile(stagedRestore.JournalFilePath);
            PutSaveBack(identity, previousDirectoryPath, saveDirectoryPath);
            throw;
        }

        long rewriteStartedTimestamp = Stopwatch.GetTimestamp();

        try
        {
            (int removedFileCount, int writtenFileCount) = SavePatcher.Apply(previousDirectoryPath, restoredDirectoryPath, plan.Steps, AfterRewriteChange);
            SavePatcher.MoveDirectory(previousDirectoryPath, saveDirectoryPath);

            stagedRestore.RemovedFileCount = removedFileCount;
            stagedRestore.WrittenFileCount = writtenFileCount;
            stagedRestore.KeptFileCount = plan.KeptFileCount;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new IOException(
                $"The go-back of {identity} stopped half-way: {exception.Message} The save waits in {stagedRestore.StagingDirectoryPath}, and Better Saves finishes the go-back by itself.",
                exception);
        }

        TryDeleteFile(stagedRestore.JournalFilePath);
        stagedRestore.RewriteDuration = Stopwatch.GetElapsedTime(rewriteStartedTimestamp);
    }

    private void PutWholeBackupInPlace(StagedRestore stagedRestore, RestorePatch patch, string saveDirectoryPath, CancellationToken cancellationToken)
    {
        string restoredDirectoryPath = stagedRestore.RestoredDirectoryPath;
        SavePatchPlan plan = patch.Plan(SaveFileCatalog.ListFolder(saveDirectoryPath));
        string restoredRootPath = BackupUnpacker.ToRootPath(restoredDirectoryPath);

        UnpackMissing(stagedRestore.Backup, patch, plan, restoredDirectoryPath, reportPercent: null, cancellationToken);

        foreach (string emptyDirectoryPath in patch.EmptyDirectoryPaths)
        {
            Directory.CreateDirectory(BackupUnpacker.ResolveInside(restoredRootPath, emptyDirectoryPath));
        }

        MoveRestoredSaveIntoPlace(restoredDirectoryPath, saveDirectoryPath, stagedRestore.PreviousDirectoryPath, hasPreviousSave: false);
        stagedRestore.WrittenFileCount = patch.FileCount;
    }

    private void SwapSave(StagedRestore stagedRestore, string saveDirectoryPath)
    {
        bool hasCurrentSave = Directory.Exists(saveDirectoryPath);

        if (hasCurrentSave)
        {
            MoveCurrentSaveAway(stagedRestore.Backup.Identity, saveDirectoryPath, stagedRestore.PreviousDirectoryPath);
        }

        MoveRestoredSaveIntoPlace(stagedRestore.RestoredDirectoryPath, saveDirectoryPath, stagedRestore.PreviousDirectoryPath, hasCurrentSave);
    }

    private BackupDescriptor? PackReplacedSave(StagedRestore stagedRestore, GameSnapshotInfo? game, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(stagedRestore.PreviousDirectoryPath))
        {
            return null;
        }

        using CrossProcessLock storeLock = CrossProcessLock.Acquire(BackupRepository.STORE_LOCK_PURPOSE, paths.BackupRootPath, STORE_LOCK_TIMEOUT);

        return repository.CreateBackupOf(stagedRestore.PreviousDirectoryPath, stagedRestore.Backup.Identity, BackupKind.PreRestore, SaveCompleteness.Closed, game, cancellationToken);
    }

    /// <summary>
    /// When even this fails, the save waits in staging without a journal, and the next look at interrupted restores renames it back.
    /// </summary>
    private void PutSaveBack(SaveIdentity identity, string previousDirectoryPath, string saveDirectoryPath)
    {
        try
        {
            SavePatcher.MoveDirectory(previousDirectoryPath, saveDirectoryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Error($"The save {identity} could not be put back after a go-back that did not happen. It is kept, unchanged, in {previousDirectoryPath}, and Better Saves puts it back by itself.", exception);
        }
    }

    private string RecoverSave(SaveIdentity identity, string stagingDirectoryPath, string previousDirectoryPath)
    {
        try
        {
            return TryReadWholeJournal(stagingDirectoryPath) is SavePatchJournal journal
                ? FinishInterruptedRewrite(identity, stagingDirectoryPath, journal)
                : RecoverPreviousSave(identity, stagingDirectoryPath, previousDirectoryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"{stagingDirectoryPath} holds {identity} from a go-back that was cut off half-way. It could not be brought back yet: {exception.Message}";
        }
    }

    private string FinishInterruptedRewrite(SaveIdentity identity, string stagingDirectoryPath, SavePatchJournal journal)
    {
        string saveDirectoryPath = paths.GetSaveDirectoryPath(identity);
        string previousDirectoryPath = Path.Combine(stagingDirectoryPath, PREVIOUS_DIRECTORY_NAME);

        if (Directory.Exists(saveDirectoryPath))
        {
            return $"{stagingDirectoryPath} holds a go-back of {identity} that was cut off half-way, and a save of that name is in place again. It was left alone. The save as it was before the go-back is kept as {journal.SafetyBackupFileName}.";
        }

        try
        {
            SavePatcher.Apply(previousDirectoryPath, Path.Combine(stagingDirectoryPath, RESTORED_DIRECTORY_NAME), journal.Steps, afterEachChange: null);
            SavePatcher.MoveDirectory(previousDirectoryPath, saveDirectoryPath);
            TryDeleteFile(Path.Combine(stagingDirectoryPath, SavePatcher.JOURNAL_FILE_NAME));

            return $"A go-back of {identity} that was cut off half-way was finished. The save as it was before is kept as {journal.SafetyBackupFileName}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return $"{stagingDirectoryPath} holds a go-back of {identity} that was cut off half-way and could not be finished: {exception.Message} The save as it was before the go-back is kept as {journal.SafetyBackupFileName}.";
        }
    }

    /// <summary>
    /// A journal that is missing or not whole means the save never changed, and one that cannot be read says nothing, so it throws.
    /// </summary>
    private static SavePatchJournal? TryReadWholeJournal(string stagingDirectoryPath)
    {
        string journalFilePath = Path.Combine(stagingDirectoryPath, SavePatcher.JOURNAL_FILE_NAME);

        return File.Exists(journalFilePath) ? SavePatcher.ReadJournal(journalFilePath) : null;
    }

    private string RecoverPreviousSave(SaveIdentity identity, string stagingDirectoryPath, string previousDirectoryPath)
    {
        string saveDirectoryPath = paths.GetSaveDirectoryPath(identity);

        if (!Directory.Exists(saveDirectoryPath))
        {
            SavePatcher.MoveDirectory(previousDirectoryPath, saveDirectoryPath);
            return $"An interrupted restore of {identity} was rolled back: the save is as it was before the restore.";
        }

        try
        {
            BackupDescriptor safetyBackup = repository.CreateBackupOf(previousDirectoryPath, identity, BackupKind.PreRestore, SaveCompleteness.Closed, game: null, CancellationToken.None);
            Directory.Delete(previousDirectoryPath, recursive: true);

            return $"A restore of {identity} was finished: the save it replaced is kept as {safetyBackup.FileName}.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException)
        {
            return $"{stagingDirectoryPath} holds the state of {identity} from before a restore. It could not be packed into a safety backup and was left alone: {exception.Message}";
        }
    }

    private StagedRestore ClaimStagingDirectory(BackupDescriptor backup)
    {
        string stagingName = DateTime.UtcNow.ToString(STAGING_NAME_FORMAT, CultureInfo.InvariantCulture);
        string stagingDirectoryPath = Path.Combine(paths.RestoreStagingRootPath, stagingName);

        for (int attemptNumber = 2; Directory.Exists(stagingDirectoryPath); attemptNumber++)
        {
            stagingDirectoryPath = Path.Combine(paths.RestoreStagingRootPath, string.Create(CultureInfo.InvariantCulture, $"{stagingName}-{attemptNumber}"));
        }

        CrossProcessLock stagingLock = CrossProcessLock.Acquire(STAGING_LOCK_PURPOSE, stagingDirectoryPath, TimeSpan.Zero);

        return new StagedRestore(backup, stagingDirectoryPath, stagingLock);
    }

    /// <summary>
    /// The rename fails while a program holds a file of the save open, so it doubles as the check that the game let go.
    /// </summary>
    private static void MoveCurrentSaveAway(SaveIdentity identity, string saveDirectoryPath, string previousDirectoryPath)
    {
        try
        {
            Directory.Move(saveDirectoryPath, previousDirectoryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new SaveInUseException(
                $"The save {identity} could not be replaced because a program still has it open. Quit to the game's main menu, or close the game, and try again. Nothing was changed.",
                exception);
        }
    }

    private void MoveRestoredSaveIntoPlace(string restoredDirectoryPath, string saveDirectoryPath, string previousDirectoryPath, bool hasPreviousSave)
    {
        try
        {
            string? gameModeDirectoryPath = Path.GetDirectoryName(saveDirectoryPath);

            if (!string.IsNullOrEmpty(gameModeDirectoryPath))
            {
                Directory.CreateDirectory(gameModeDirectoryPath);
            }

            Directory.Move(restoredDirectoryPath, saveDirectoryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (hasPreviousSave)
            {
                Directory.Move(previousDirectoryPath, saveDirectoryPath);
                log.Error("The restored save could not be moved into place. The previous save was put back.", exception);
            }

            throw;
        }
    }

    private UnpackedBackup UnpackAndCheck(
        BackupDescriptor backup,
        string destinationDirectoryPath,
        BackupManifest manifest,
        Action<int>? reportPercent,
        CancellationToken cancellationToken)
    {
        WorkProgress progress = new(manifest.FileCount, manifest.TotalBytes, BackupUnpacker.FILE_COST_BYTES);

        Action? onProgress = progress.CreatePercentReporter(reportPercent);
        onProgress?.Invoke();
        UnpackedBackup unpackedBackup;

        try
        {
            unpackedBackup = BackupUnpacker.Unpack(backup.FilePath, destinationDirectoryPath, UnpackWriterCount, progress, onProgress, cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"{backup.FileName} is damaged and was not restored. {exception.Message}", exception);
        }

        if (!string.Equals(unpackedBackup.ContentDigest, manifest.ContentDigest, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{backup.FileName} is damaged and was not restored. The unpacked files do not match the digest in its manifest.");
        }

        reportPercent?.Invoke(WorkProgress.FULL_PERCENT);
        return unpackedBackup;
    }

    private UnpackedFiles UnpackMissing(
        BackupDescriptor backup,
        RestorePatch patch,
        SavePatchPlan plan,
        string restoredDirectoryPath,
        Action<int>? reportPercent,
        CancellationToken cancellationToken)
    {
        try
        {
            return patch.UnpackMissing(plan, restoredDirectoryPath, UnpackWriterCount, reportPercent, cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"{backup.FileName} is damaged and was not restored. {exception.Message}", exception);
        }
    }

    private void TryDeleteStagingRootIfEmpty()
    {
        try
        {
            if (Directory.Exists(paths.RestoreStagingRootPath) && !Directory.EnumerateFileSystemEntries(paths.RestoreStagingRootPath).Any())
            {
                Directory.Delete(paths.RestoreStagingRootPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Warning($"{paths.RestoreStagingRootPath} could not be removed: {exception.Message}");
        }
    }

    private void TryDeleteDirectory(string directoryPath)
    {
        try
        {
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Warning($"{directoryPath} could not be removed: {exception.Message}");
        }
    }

    private void TryDeleteFile(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Warning($"{filePath} could not be removed: {exception.Message}");
        }
    }
}
