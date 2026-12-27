using System.IO.Compression;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;
using BetterSaves.Tests.Watching;
using static BetterSaves.Tests.TestWorkspace;

namespace BetterSaves.Tests.Restore;

public sealed class SaveRestorerTests
{
    private const string CHANGED_FILE_PATH = "map_t.bin";
    private const string DELETED_FILE_PATH = "map/1201/805.bin";
    private const string ADDED_FILE_PATH = "map/1300/900.bin";
    private const string ADDED_DIRECTORY_PATH = "map/1300";
    private const string CHUNK_PATH = "map/1200/800.bin";
    private const string EMPTY_DIRECTORY_PATH = "radio/data";

    // The changed and the deleted file, and the sample save's database with its journal, whose stamps prove nothing.
    private const int DIFFERING_FILE_COUNT = 4;
    private const string LARGE_FILE_PATH = "map_visited.bin";
    private const int LARGE_FILE_BYTES = (3 * 1024 * 1024) + 517;
    private const int LARGE_FILE_SEED = 7;
    private const int FULL_PERCENT = 100;

    // The sample save has more than a hundred files, so the percent has many steps to take.
    private const int MINIMUM_REPORTED_STEP_COUNT = 10;

    private const string STAGING_DIRECTORY_NAME = "20261202-060000-000";

    private static readonly TimeSpan OTHER_PROGRAM_WORK_TIME = TimeSpan.FromMilliseconds(300);

    [Fact]
    public void ARestoreBringsBackEveryFileAndKeepsTheStateItReplaced()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);

        ChangeSave(workspace);
        Dictionary<string, byte[]> changedContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        RestoreResult result = restorer.Restore(backup, CancellationToken.None);

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Equal(originalContentMap.Count, result.FileCount);
        Assert.True(Directory.Exists(Path.Combine(workspace.SaveDirectoryPath, EMPTY_DIRECTORY_PATH)));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));

        Assert.NotNull(result.SafetyBackup);
        Assert.Equal(BackupKind.PreRestore, result.SafetyBackup.Kind);

        restorer.Restore(result.SafetyBackup, CancellationToken.None);

        AssertSameTree(changedContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void ARestoreKeepsTheWriteTimesOfTheFiles()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        string filePath = Path.Combine(workspace.SaveDirectoryPath, CHANGED_FILE_PATH);
        DateTime originalWriteTime = new(2026, 11, 20, 12, 54, 40, DateTimeKind.Local);
        File.SetLastWriteTime(filePath, originalWriteTime);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        File.WriteAllBytes(filePath, [9, 9, 9]);

        new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None);

        Assert.Equal(originalWriteTime, File.GetLastWriteTime(filePath));
    }

    [Fact]
    public void ASaveThatWasDeletedComesBack()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);

        RestoreResult result = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None);

        Assert.Null(result.SafetyBackup);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void ADamagedBackupIsRefusedAndTheSaveIsNotTouched()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        byte[] archiveBytes = File.ReadAllBytes(backup.FilePath);
        archiveBytes[archiveBytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(backup.FilePath, archiveBytes);

        Assert.Throws<InvalidDataException>(() =>
            new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None));
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Single(workspace.Repository.ListBackups(workspace.Identity));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void ABackupWithAnEntryThatPointsOutsideTheSaveIsRefusedAndNothingIsWrittenThere()
    {
        const string ESCAPING_ENTRY_NAME = "../outside.bin";

        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        RewriteArchive(backup.FilePath, (entryIndex, rewrittenArchive) =>
        {
            if (entryIndex == 0)
            {
                using Stream escapingStream = rewrittenArchive.CreateEntry(ESCAPING_ENTRY_NAME).Open();
                escapingStream.Write([6, 6, 6]);
            }
        });

        Assert.Throws<InvalidDataException>(() =>
            new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None));
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Empty(Directory.EnumerateFiles(workspace.RootPath, Path.GetFileName(ESCAPING_ENTRY_NAME), SearchOption.AllDirectories));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void AWriterThatFailsWhileTheQueueIsFullEndsTheUnpackingWithItsOwnError()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        // The first file comes again right after the second entry, so the one writer fails on its third file while the files behind it fill its queue.
        string? firstFileName = null;
        RewriteArchive(backup.FilePath, (entryIndex, rewrittenArchive) =>
        {
            if (firstFileName is not null && entryIndex == 1)
            {
                using Stream duplicateStream = rewrittenArchive.CreateEntry(firstFileName).Open();
                duplicateStream.Write([1, 2, 3]);
            }
        }, (entryIndex, entryName) => firstFileName ??= entryIndex == 0 ? entryName : null);

        Exception failure = Assert.ThrowsAny<Exception>(() =>
            new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance) { UnpackWriterCount = 1 }.Restore(backup, CancellationToken.None));

        Assert.IsAssignableFrom<IOException>(failure);
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void AnUnpackingThatIsStoppedLeavesNothingBehind()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        using CancellationTokenSource stopSource = new();

        // Stopped as soon as the unpacking has started.
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Stage(backup, _ => stopSource.Cancel(), stopSource.Token));
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void ASaveTheGameStillHasOpenIsNotReplaced()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        // The game keeps its player database open the way Java does, letting others read and write but not delete or rename.
        using (FileStream openDatabase = new(Path.Combine(workspace.SaveDirectoryPath, "players.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Throws<SaveInUseException>(() =>
                new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None));
        }

        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath) && Directory.EnumerateFileSystemEntries(workspace.Paths.RestoreStagingRootPath).Any());
    }

    [Fact]
    public void ABackupIsUnpackedAtOnceAndPutInPlaceWhenTheGameLetsGoOfTheSave()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> changedContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);
        GameSnapshotInfo closedSave = new() { CharacterName = "Bob Smith", PlayerState = PlayerState.Dead };
        StagedRestore stagedRestore;

        using (FileStream openDatabase = new(Path.Combine(workspace.SaveDirectoryPath, "players.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            stagedRestore = restorer.Stage(backup, CancellationToken.None);

            Assert.Equal(originalContentMap.Count, stagedRestore.FileCount);
            Assert.Throws<SaveInUseException>(() => restorer.PutInPlace(stagedRestore, closedSave, CancellationToken.None));
            Assert.Throws<SaveInUseException>(() => restorer.PutInPlace(stagedRestore, closedSave, CancellationToken.None));
        }

        AssertSameTree(changedContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Single(workspace.Repository.ListBackups(workspace.Identity));

        restorer.PutInPlace(stagedRestore, closedSave, CancellationToken.None);

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));

        BackupDescriptor? safetyBackup = restorer.KeepReplacedSave(stagedRestore, closedSave, CancellationToken.None);

        Assert.NotNull(safetyBackup);
        Assert.Equal(BackupKind.PreRestore, safetyBackup.Kind);
        Assert.Equal(PlayerState.Dead, BackupVerifier.TryReadManifest(safetyBackup.FilePath)?.Game?.PlayerState);
        Assert.Equal(2, workspace.Repository.ListBackups(workspace.Identity).Count);
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));

        restorer.Restore(safetyBackup, CancellationToken.None);

        AssertSameTree(changedContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AnUnpackedBackupThatIsNotWantedAfterAllLeavesNothingBehind()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);

        Assert.True(Directory.Exists(stagedRestore.StagingDirectoryPath));

        restorer.Discard(stagedRestore);

        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Single(workspace.Repository.ListBackups(workspace.Identity));
    }

    [Fact]
    public void ARestoreThatStillWaitsForTheGameIsLeftAloneByTheCleanUp()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        SaveRestorer waitingRestorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);
        StagedRestore stagedRestore = waitingRestorer.Stage(backup, CancellationToken.None);

        List<string> messages = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).RecoverInterruptedRestores();

        Assert.Empty(messages);
        Assert.True(Directory.Exists(stagedRestore.StagingDirectoryPath));

        waitingRestorer.PutInPlace(stagedRestore, game: null, CancellationToken.None);
        waitingRestorer.KeepReplacedSave(stagedRestore, game: null, CancellationToken.None);

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AnUnpackedBackupLeftBehindByAProgramThatEndedIsRemoved()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        // A program that ends, however it ends, lets go of its claim on the staging folder.
        restorer.Stage(backup, CancellationToken.None).Release();

        List<string> messages = restorer.RecoverInterruptedRestores();

        Assert.Empty(messages);
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void ASaveCountsAsBeingRestoredAlsoWhileACutOffRestoreIsLeftBehind()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        SaveIdentity otherIdentity = new(TestWorkspace.GAME_MODE, "AnotherSave");
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        Assert.False(restorer.IsBeingRestored(workspace.Identity));

        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);

        Assert.True(restorer.IsBeingRestored(workspace.Identity));
        Assert.False(restorer.IsBeingRestored(otherIdentity));

        // As a program leaves it that ended before the restore did.
        stagedRestore.Release();

        Assert.True(restorer.IsBeingRestored(workspace.Identity));

        restorer.RecoverInterruptedRestores();

        Assert.False(restorer.IsBeingRestored(workspace.Identity));
    }

    [Fact]
    public void ARestoreThatWasCutOffBeforeItsSafetyBackupGetsItAfterwards()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> changedContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        // Without its list of files the backup is swapped in whole, and this is the state a power cut leaves right after the swap.
        TestWorkspace.RemoveIndexFromBackup(backup.FilePath);
        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);
        Assert.False(stagedRestore.RewritesInPlace);
        restorer.PutInPlace(stagedRestore, game: null, CancellationToken.None);
        stagedRestore.Release();

        Assert.Equal(RestoreActivity.None, restorer.FindActivity());

        List<string> messages = restorer.RecoverInterruptedRestores();
        BackupDescriptor? safetyBackup = workspace.Repository.ListBackups(workspace.Identity).Find(static candidate => candidate.Kind == BackupKind.PreRestore);

        Assert.Single(messages);
        Assert.NotNull(safetyBackup);
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));

        restorer.Restore(safetyBackup, CancellationToken.None);

        AssertSameTree(changedContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void ARestoreThatWasCutOffHalfWayIsRolledBack()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        // What a power cut between the two renames leaves.
        MoveSaveIntoStaging(workspace);

        List<string> messages = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).RecoverInterruptedRestores();

        Assert.Single(messages);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void AGoBackRewritesOnlyTheFilesThatDifferAndLeavesTheRestAsTheyWere()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> changedContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        string untouchedFilePath = Path.Combine(workspace.SaveDirectoryPath, CHUNK_PATH);
        DateTime untouchedCreationUtc = File.GetCreationTimeUtc(untouchedFilePath);
        DateTime untouchedWriteUtc = File.GetLastWriteTimeUtc(untouchedFilePath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);

        Assert.True(stagedRestore.RewritesInPlace);
        Assert.Equal(DIFFERING_FILE_COUNT, stagedRestore.UnpackedFileCount);

        restorer.PutInPlace(stagedRestore, game: null, CancellationToken.None);
        BackupDescriptor? safetyBackup = restorer.KeepReplacedSave(stagedRestore, game: null, CancellationToken.None);

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Equal(DIFFERING_FILE_COUNT, stagedRestore.WrittenFileCount);
        Assert.Equal(1, stagedRestore.RemovedFileCount);
        Assert.Equal(originalContentMap.Count - DIFFERING_FILE_COUNT, stagedRestore.KeptFileCount);

        Assert.Equal(untouchedCreationUtc, File.GetCreationTimeUtc(untouchedFilePath));
        Assert.Equal(untouchedWriteUtc, File.GetLastWriteTimeUtc(untouchedFilePath));

        Assert.False(Directory.Exists(Path.Combine(workspace.SaveDirectoryPath, ADDED_DIRECTORY_PATH)));
        Assert.True(Directory.Exists(Path.Combine(workspace.SaveDirectoryPath, EMPTY_DIRECTORY_PATH)));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));

        Assert.NotNull(safetyBackup);

        restorer.Restore(safetyBackup, CancellationToken.None);

        AssertSameTree(changedContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void TheBackupAfterAGoBackReadsOnlyTheFilesTheGoBackWrote()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);

        new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None);
        BackupDescriptor nextBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        BackupManifest? nextManifest = BackupVerifier.TryReadManifest(nextBackup.FilePath);

        Assert.NotNull(nextManifest);
        Assert.Equal(nextManifest.FileCount - DIFFERING_FILE_COUNT, nextManifest.ReusedFileCount);
    }

    [Fact]
    public void WhatTheGameWritesOnItsWayOutIsBroughtBackToo()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);
        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);

        // The game's last save on its way to the main menu writes a file that did not differ a moment ago.
        workspace.WriteSaveFile(CHUNK_PATH, [1, 2, 3, 4, 5]);
        restorer.PutInPlace(stagedRestore, game: null, CancellationToken.None);
        restorer.KeepReplacedSave(stagedRestore, game: null, CancellationToken.None);

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Equal(DIFFERING_FILE_COUNT, stagedRestore.UnpackedFileCount);
        Assert.Equal(DIFFERING_FILE_COUNT + 1, stagedRestore.WrittenFileCount);
    }

    [Fact]
    public void AGoBackThatWasCutOffWhileItRewroteTheSaveIsFinishedOnTheNextStart()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> changedContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        workspace.CutOffRestore(backup).Release();

        List<string> messages = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).RecoverInterruptedRestores();

        Assert.Single(messages);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.True(Directory.Exists(Path.Combine(workspace.SaveDirectoryPath, EMPTY_DIRECTORY_PATH)));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));

        BackupDescriptor? safetyBackup = workspace.Repository.ListBackups(workspace.Identity).Find(static candidate => candidate.Kind == BackupKind.PreRestore);

        Assert.NotNull(safetyBackup);

        new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(safetyBackup, CancellationToken.None);

        AssertSameTree(changedContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AGoBackThatIsStoppedBeforeTheSaveChangesLeavesTheSaveAsItWas()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);
        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);
        using CancellationTokenSource stopSource = new();

        // The game's last save writes one more file, so there is something left to unpack when the stop comes.
        workspace.WriteSaveFile(CHUNK_PATH, [1, 2, 3, 4, 5]);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        stopSource.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => restorer.PutInPlace(stagedRestore, game: null, stopSource.Token));
        restorer.Discard(stagedRestore);

        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Single(workspace.Repository.ListBackups(workspace.Identity));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void ABackupThatDoesNotListItsFilesIsUnpackedWhole()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, null, CancellationToken.None);
        ChangeSave(workspace);
        TestWorkspace.RemoveIndexFromBackup(backup.FilePath);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        StagedRestore stagedRestore = restorer.Stage(backup, CancellationToken.None);
        restorer.PutInPlace(stagedRestore, game: null, CancellationToken.None);
        BackupDescriptor? safetyBackup = restorer.KeepReplacedSave(stagedRestore, game: null, CancellationToken.None);

        Assert.False(stagedRestore.RewritesInPlace);
        Assert.Equal(originalContentMap.Count, stagedRestore.UnpackedFileCount);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.True(Directory.Exists(Path.Combine(workspace.SaveDirectoryPath, EMPTY_DIRECTORY_PATH)));
        Assert.NotNull(safetyBackup);
    }

    [Fact]
    public void AGoBackWhoseJournalWasCutOffWhileItWasWrittenIsRolledBack()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        // What a power cut leaves while the journal is written, the save moved away unchanged and the journal without its last line.
        string journalFilePath = Path.Combine(MoveSaveIntoStaging(workspace), "patch.txt");
        SavePatcher.WriteJournal(journalFilePath, "2026-12-02_06-00-00_prerestore_closed.zip", new SavePatchSteps([CHANGED_FILE_PATH, CHUNK_PATH], [], []));

        Assert.NotNull(SavePatcher.ReadJournal(journalFilePath));

        byte[] wholeJournal = File.ReadAllBytes(journalFilePath);
        int lastLineStart = wholeJournal.AsSpan(0, wholeJournal.Length - 1).LastIndexOf((byte)'\n') + 1;
        File.WriteAllBytes(journalFilePath, wholeJournal[..lastLineStart]);

        List<string> messages = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).RecoverInterruptedRestores();

        Assert.Single(messages);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void ARestoreIsUnderWayWhileItsProgramRunsAndCutOffOnceItHasEnded()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        Assert.Equal(RestoreActivity.None, restorer.FindActivity());

        StagedRestore cutOffRestore = workspace.CutOffRestore(backup);

        Assert.Equal(RestoreActivity.UnderWay, restorer.FindActivity());

        cutOffRestore.Release();

        Assert.Equal(RestoreActivity.CutOff, restorer.FindActivity());

        restorer.RecoverInterruptedRestores();

        Assert.Equal(RestoreActivity.None, restorer.FindActivity());
    }

    [Fact]
    public void AnUnpackedBackupOfADeletedGameIsNoSaveToBringBack()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
        restorer.Stage(backup, CancellationToken.None).Release();

        Assert.Equal(RestoreActivity.None, restorer.FindActivity());
    }

    [Fact]
    public void ASaveThatIsStillInUseComesBackAtALaterTryAndIsLoggedOnce()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        string usedFilePath = Path.Combine(MoveSaveIntoStaging(workspace), "previous", CHANGED_FILE_PATH);
        RecordingLog log = new();
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, log);
        string refusalMessage;

        using (File.OpenRead(usedFilePath))
        {
            refusalMessage = Assert.Single(restorer.RecoverInterruptedRestores());

            Assert.Equal([refusalMessage], restorer.RecoverInterruptedRestores());
            Assert.Equal(RestoreActivity.CutOff, restorer.FindActivity());
        }

        string recoveryMessage = Assert.Single(restorer.RecoverInterruptedRestores());

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Equal($"WARN  {refusalMessage}{Environment.NewLine}WARN  {recoveryMessage}", log.ToString());
    }

    [Fact]
    public void AGoBackWhoseJournalCannotBeReadYetIsFinishedAtALaterTry()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        StagedRestore cutOffRestore = workspace.CutOffRestore(backup);
        cutOffRestore.Release();
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);

        using (new FileStream(cutOffRestore.JournalFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            restorer.RecoverInterruptedRestores();

            // The save is half rewritten, so the game must not get it like this.
            Assert.False(Directory.Exists(workspace.SaveDirectoryPath));
        }

        restorer.RecoverInterruptedRestores();

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void ARestoreThatAnotherProgramFinishesInTheMeantimeLeavesNothingToRecover()
    {
        using TestWorkspace workspace = new();
        Directory.CreateDirectory(Path.Combine(workspace.Paths.RestoreStagingRootPath, STAGING_DIRECTORY_NAME));
        using ManualResetEventSlim isOtherProgramAtWork = new();
        Thread otherProgram = new(() =>
        {
            using CrossProcessLock storeLock = CrossProcessLock.Acquire(BackupRepository.STORE_LOCK_PURPOSE, workspace.Paths.BackupRootPath, TimeSpan.Zero);
            isOtherProgramAtWork.Set();

            // Long enough for the recovery below to wait for the lock.
            Thread.Sleep(OTHER_PROGRAM_WORK_TIME);
            Directory.Delete(workspace.Paths.RestoreStagingRootPath, recursive: true);
        });
        otherProgram.Start();
        isOtherProgramAtWork.Wait();

        List<string> messages = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).RecoverInterruptedRestores();
        otherProgram.Join();

        Assert.Empty(messages);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public void HoweverManyThreadsWriteTheFilesTheSaveComesBackTheSame(int writerCount)
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);

        RestoreResult result = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance) { UnpackWriterCount = writerCount }
            .Restore(backup, CancellationToken.None);

        Assert.Equal(originalContentMap.Count, result.FileCount);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.True(Directory.Exists(Path.Combine(workspace.SaveDirectoryPath, EMPTY_DIRECTORY_PATH)));
    }

    [Fact]
    public void AFileTooLargeToWaitInMemoryForAWriterComesBackByteForByte()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();

        // Larger than what the unpacker hands to its writers in one piece, and not a whole number of its chunks.
        string largeFilePath = workspace.WriteSaveFile(LARGE_FILE_PATH, TestWorkspace.RandomBytes(new Random(LARGE_FILE_SEED), LARGE_FILE_BYTES));
        DateTime originalWriteTime = new(2026, 11, 20, 12, 54, 40, DateTimeKind.Local);
        File.SetLastWriteTime(largeFilePath, originalWriteTime);
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        File.WriteAllBytes(largeFilePath, [9, 9, 9]);

        new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None);

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Equal(originalWriteTime, File.GetLastWriteTime(largeFilePath));
    }

    [Fact]
    public void TheUnpackingSaysHowFarItIsFromNothingToAllOfIt()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        SaveRestorer restorer = new(workspace.Paths, workspace.Repository, NullLog.Instance);
        List<int> reportedPercents = [];

        StagedRestore stagedRestore = restorer.Stage(backup, reportedPercents.Add, CancellationToken.None);
        restorer.Discard(stagedRestore);

        Assert.Equal(0, reportedPercents[0]);
        Assert.Equal(FULL_PERCENT, reportedPercents[^1]);
        Assert.True(reportedPercents.Count >= MINIMUM_REPORTED_STEP_COUNT, $"Only {reportedPercents.Count} steps were reported: {string.Join(", ", reportedPercents)}.");

        for (int reportIndex = 1; reportIndex < reportedPercents.Count; reportIndex++)
        {
            Assert.True(reportedPercents[reportIndex] > reportedPercents[reportIndex - 1], $"Not rising: {string.Join(", ", reportedPercents)}.");
        }

        Assert.True(stagedRestore.ByteCount > 0);
    }

    [Fact]
    public void AFileThatAWriterCannotWriteRefusesTheRestoreAndLeavesTheSaveAsItIs()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeSave(workspace);
        Dictionary<string, byte[]> contentBeforeRestoreMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        // The archive names one file twice, and whichever writer comes second cannot create it.
        using (FileStream archiveFile = new(backup.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (ZipArchive archive = new(archiveFile, ZipArchiveMode.Update))
        {
            using Stream duplicateStream = archive.CreateEntry(CHANGED_FILE_PATH).Open();
            duplicateStream.Write([1, 2, 3]);
        }

        // The error of the writer reaches the caller as what it is, and not as a stop or as a damaged backup.
        Assert.Throws<IOException>(() =>
            new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None));
        AssertSameTree(contentBeforeRestoreMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
        Assert.Single(workspace.Repository.ListBackups(workspace.Identity));
    }

    private static void RewriteArchive(string archiveFilePath, Action<int, ZipArchive> afterEntry, Action<int, string>? onEntry = null)
    {
        string rewrittenFilePath = archiveFilePath + ".rewritten";

        using (ZipArchive originalArchive = ZipFile.OpenRead(archiveFilePath))
        using (ZipArchive rewrittenArchive = ZipFile.Open(rewrittenFilePath, ZipArchiveMode.Create))
        {
            int entryIndex = 0;

            foreach (ZipArchiveEntry originalEntry in originalArchive.Entries)
            {
                onEntry?.Invoke(entryIndex, originalEntry.FullName);
                ZipArchiveEntry copiedEntry = rewrittenArchive.CreateEntry(originalEntry.FullName);
                copiedEntry.LastWriteTime = originalEntry.LastWriteTime;

                using (Stream originalStream = originalEntry.Open())
                using (Stream copiedStream = copiedEntry.Open())
                {
                    originalStream.CopyTo(copiedStream);
                }

                afterEntry(entryIndex, rewrittenArchive);
                entryIndex++;
            }
        }

        File.Move(rewrittenFilePath, archiveFilePath, overwrite: true);
    }

    /// <summary>
    /// Leaves the save unchanged in staging, with nothing in its place, and returns the staging folder.
    /// </summary>
    private static string MoveSaveIntoStaging(TestWorkspace workspace)
    {
        string stagingDirectoryPath = Path.Combine(workspace.Paths.RestoreStagingRootPath, STAGING_DIRECTORY_NAME);
        Directory.CreateDirectory(stagingDirectoryPath);
        File.WriteAllText(Path.Combine(stagingDirectoryPath, "restore.txt"), workspace.Identity.ToString());
        Directory.Move(workspace.SaveDirectoryPath, Path.Combine(stagingDirectoryPath, "previous"));
        return stagingDirectoryPath;
    }

    private static void ChangeSave(TestWorkspace workspace)
    {
        workspace.WriteSaveFile(CHANGED_FILE_PATH, [1, 2, 3]);
        workspace.WriteSaveFile(ADDED_FILE_PATH, [4, 5, 6, 7]);
        File.Delete(Path.Combine(workspace.SaveDirectoryPath, DELETED_FILE_PATH));
    }
}
