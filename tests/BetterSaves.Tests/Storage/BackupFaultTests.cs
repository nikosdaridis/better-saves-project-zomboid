using System.IO.Compression;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;
using static BetterSaves.Tests.TestWorkspace;

namespace BetterSaves.Tests.Storage;

public sealed class BackupFaultTests
{
    private const string CHANGED_FILE_PATH = "map_t.bin";
    private const string CHUNK_PATH = "map/1200/800.bin";

    public enum ArchiveChange
    {
        ManifestRemoved,
        FileRemoved,
        FileExchanged
    }

    [Theory]
    [InlineData(ArchiveChange.ManifestRemoved, "has no manifest")]
    [InlineData(ArchiveChange.FileRemoved, "its manifest lists 105 files")]
    [InlineData(ArchiveChange.FileExchanged, "does not match the digest")]
    public void AnArchiveThatOpensButWasChangedIsFoundAndNeverRestored(ArchiveChange change, string expectedProblem)
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        ChangeArchive(backup.FilePath, change);
        workspace.WriteSaveFile(CHANGED_FILE_PATH, [9, 9, 9]);
        Dictionary<string, byte[]> contentBeforeRestoreMap = ReadTree(workspace.SaveDirectoryPath);

        BackupVerification verification = BackupVerifier.Verify(backup.FilePath, CancellationToken.None);

        Assert.False(verification.IsValid);
        Assert.Contains(expectedProblem, verification.Problem, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() =>
            new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None));
        AssertSameTree(contentBeforeRestoreMap, ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    /// <summary>
    /// A zip archive holds only the years 1980 to 2107.
    /// </summary>
    [Theory]
    [InlineData(1975)]
    [InlineData(2150)]
    public void AFileFromAYearThatAZipArchiveCannotHoldIsBackedUpAndComesBack(int writtenInYear)
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        string filePath = Path.Combine(workspace.SaveDirectoryPath, CHANGED_FILE_PATH);
        File.SetLastWriteTimeUtc(filePath, new DateTime(writtenInYear, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        Dictionary<string, byte[]> originalContentMap = ReadTree(workspace.SaveDirectoryPath);

        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        File.Delete(filePath);
        new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None);

        BackupVerification verification = BackupVerifier.Verify(backup.FilePath, CancellationToken.None);
        Assert.True(verification.IsValid, verification.Problem);
        AssertSameTree(originalContentMap, ReadTree(workspace.SaveDirectoryPath));
    }

    private static void ChangeArchive(string backupFilePath, ArchiveChange change)
    {
        using ZipArchive archive = ZipFile.Open(backupFilePath, ZipArchiveMode.Update);
        ZipArchiveEntry? changedEntry = archive.GetEntry(change == ArchiveChange.ManifestRemoved ? BackupManifest.ARCHIVE_ENTRY_NAME : CHUNK_PATH);
        Assert.NotNull(changedEntry);

        if (change != ArchiveChange.FileExchanged)
        {
            changedEntry.Delete();
            return;
        }

        using Stream entryStream = changedEntry.Open();
        entryStream.Write(new byte[entryStream.Length]);
    }
}
