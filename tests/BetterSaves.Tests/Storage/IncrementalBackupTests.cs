using BetterSaves.Capture;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Storage;
using BetterSaves.Tests.Watching;

namespace BetterSaves.Tests.Storage;

public sealed class IncrementalBackupTests
{
    // The sample save's database and its journal, which no backup takes over from the one before.
    private const int DATABASE_FILE_COUNT = 2;
    private const string CHUNK_PATH = "map/1200/800.bin";

    [Fact]
    public void ASecondBackupTakesTheUnchangedFilesOverAndPassesTheFullCheck()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        int fileCount = CountSaveFiles(workspace.SaveDirectoryPath);

        BackupDescriptor firstBackup = CreateBackup(workspace.Repository, workspace);
        BackupDescriptor secondBackup = CreateBackup(workspace.Repository, workspace);

        Assert.Equal(0, AssertPassesTheFullCheck(firstBackup).ReusedFileCount);
        Assert.Equal(fileCount - DATABASE_FILE_COUNT, AssertPassesTheFullCheck(secondBackup).ReusedFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(secondBackup.FilePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void ABackupStoreThatStartsAfreshTakesFilesOverFromTheNewestBackupOnDisk()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        int fileCount = CountSaveFiles(workspace.SaveDirectoryPath);
        CreateBackup(workspace.Repository, workspace);

        BackupRepository restartedRepository = new(workspace.Paths, workspace.Options, NullLog.Instance, TimeProvider.System);
        BackupDescriptor secondBackup = CreateBackup(restartedRepository, workspace);

        Assert.Equal(fileCount - DATABASE_FILE_COUNT, AssertPassesTheFullCheck(secondBackup).ReusedFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(secondBackup.FilePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void ABackupWithoutAnIndexMakesTheNextBackupReadEveryFile()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        BackupDescriptor firstBackup = CreateBackup(workspace.Repository, workspace);

        TestWorkspace.RemoveIndexFromBackup(firstBackup.FilePath);

        BackupDescriptor secondBackup = CreateBackup(workspace.Repository, workspace);

        Assert.Equal(0, AssertPassesTheFullCheck(secondBackup).ReusedFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(secondBackup.FilePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void ADamagedBackupBeforeCostsNoBackup()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        int fileCount = CountSaveFiles(workspace.SaveDirectoryPath);
        RecordingLog log = new();
        BackupRepository repository = new(workspace.Paths, workspace.Options, log, TimeProvider.System);
        BackupDescriptor firstBackup = CreateBackup(repository, workspace);
        ReuseSource? firstSource = ReuseSource.TryLoad(firstBackup.FilePath);
        Assert.NotNull(firstSource);
        IndexedEntry chunkEntry = firstSource.EntryMap[CHUNK_PATH];

        ArchiveAssert.FlipByte(firstBackup.FilePath, chunkEntry.EntryOffset + chunkEntry.File.HeaderLength + (chunkEntry.File.CompressedLength / 2));
        BackupDescriptor secondBackup = CreateBackup(repository, workspace);
        BackupDescriptor thirdBackup = CreateBackup(repository, workspace);

        Assert.Equal(0, AssertPassesTheFullCheck(secondBackup).ReusedFileCount);
        Assert.Contains("could not lend its unchanged files", log.ToString(), StringComparison.Ordinal);
        ArchiveAssert.HoldsExactlyTheFolder(secondBackup.FilePath, workspace.SaveDirectoryPath);

        Assert.Equal(fileCount - DATABASE_FILE_COUNT, AssertPassesTheFullCheck(thirdBackup).ReusedFileCount);
    }

    [Fact]
    public void TheSafetyBackupOfAReplacedSaveTakesItsFilesOverFromTheBackupBefore()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        int fileCount = CountSaveFiles(workspace.SaveDirectoryPath);
        CreateBackup(workspace.Repository, workspace);

        // A restore packs the replaced save after moving it aside, and a move keeps every file's time.
        string replacedSavePath = workspace.SaveDirectoryPath + "-replaced";
        Directory.Move(workspace.SaveDirectoryPath, replacedSavePath);
        BackupDescriptor safetyBackup = workspace.Repository.CreateBackupOf(
            replacedSavePath,
            workspace.Identity,
            BackupKind.PreRestore,
            SaveCompleteness.Closed,
            null,
            CancellationToken.None);

        Assert.Equal(fileCount - DATABASE_FILE_COUNT, AssertPassesTheFullCheck(safetyBackup).ReusedFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(safetyBackup.FilePath, replacedSavePath);
    }

    private static BackupDescriptor CreateBackup(BackupRepository repository, TestWorkspace workspace) =>
        repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);

    private static BackupManifest AssertPassesTheFullCheck(BackupDescriptor backup)
    {
        BackupVerification verification = BackupVerifier.Verify(backup.FilePath, CancellationToken.None);

        Assert.True(verification.IsValid, verification.Problem);
        Assert.NotNull(verification.Manifest);
        return verification.Manifest;
    }

    private static int CountSaveFiles(string saveDirectoryPath) =>
        Directory.EnumerateFiles(saveDirectoryPath, "*", SearchOption.AllDirectories).Count();
}
