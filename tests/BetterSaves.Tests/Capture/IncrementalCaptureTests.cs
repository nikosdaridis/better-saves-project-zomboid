using System.IO.Compression;
using BetterSaves.Capture;

namespace BetterSaves.Tests.Capture;

public sealed class IncrementalCaptureTests
{
    // The sample save holds a database and its journal, which are always read and never taken over.
    private const int DATABASE_FILE_COUNT = 2;
    private const string DATABASE_PATH = "players.db";
    private const string CHUNK_PATH = "map/1200/800.bin";
    private const string TIME_FILE_PATH = "map_t.bin";
    private const string LARGE_FILE_PATH = "map_meta.bin";

    // A header asks for this zip version when it carries the zip64 field, as a file packed from disk does.
    private const ushort ZIP64_VERSION_NEEDED = 45;

    private static readonly TimeSpan HALF_AN_HOUR = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan WRITE_DELAY = TimeSpan.FromMilliseconds(300);

    private static readonly SaveCaptureSettings QUICK_SETTINGS = new()
    {
        MinimumPassGap = TimeSpan.FromMilliseconds(20),
        SettleDelay = TimeSpan.FromMilliseconds(10)
    };

    [Fact]
    public void AnUnchangedSaveIsTakenOverExceptForItsDatabase()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.WriteSaveFile("empty.bin", []);
        workspace.MarkEverySaveFileWrittenLongAgo();
        int fileCount = CountSaveFiles(workspace);
        SaveCapturer capturer = new(QUICK_SETTINGS);

        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);
        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);
        CapturedArchive third = CaptureInto(capturer, workspace, "third.zip", second.Source);

        Assert.Equal((fileCount, 0), (first.Result.ReadFileCount, first.Result.ReusedFileCount));
        Assert.Equal((DATABASE_FILE_COUNT, fileCount - DATABASE_FILE_COUNT), (second.Result.ReadFileCount, second.Result.ReusedFileCount));
        Assert.Equal((DATABASE_FILE_COUNT, fileCount - DATABASE_FILE_COUNT), (third.Result.ReadFileCount, third.Result.ReusedFileCount));
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
        ArchiveAssert.HoldsExactlyTheFolder(third.ArchivePath, workspace.SaveDirectoryPath);
        Assert.False(FindFile(third, DATABASE_PATH).IsReusable);
        Assert.True(FindFile(third, CHUNK_PATH).IsReusable);
    }

    [Fact]
    public void AFileWrittenSinceIsReadAndEveryOtherFileTakenOver()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        SaveCapturer capturer = new(QUICK_SETTINGS);
        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);

        // It keeps the same length, so only the time of the write tells the two versions apart.
        string chunkFilePath = workspace.WriteSaveFile(CHUNK_PATH, TestWorkspace.RandomBytes(new Random(41), (int)FindFile(first, CHUNK_PATH).Length));
        File.SetLastWriteTimeUtc(chunkFilePath, DateTime.UtcNow - HALF_AN_HOUR);

        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);

        Assert.Equal(DATABASE_FILE_COUNT + 1, second.Result.ReadFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AFileAddedSinceIsReadAndAFileRemovedSinceIsLeftOut()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        SaveCapturer capturer = new(QUICK_SETTINGS);
        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);

        workspace.WriteSaveFile("map/1300/900.bin", TestWorkspace.RandomBytes(new Random(43), 5_000));
        File.Delete(Path.Combine(workspace.SaveDirectoryPath, "map", "1201", "801.bin"));

        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);

        Assert.Equal(DATABASE_FILE_COUNT + 1, second.Result.ReadFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AFileWrittenJustBeforeACaptureIsReadAgainByTheNextOne()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();

        // Half an hour of quiet time makes this file count as just written however slowly the test runs.
        workspace.WriteSaveFile(TIME_FILE_PATH, TestWorkspace.RandomBytes(new Random(47), 566));
        SaveCapturer capturer = new(new SaveCaptureSettings
        {
            MinimumPassGap = QUICK_SETTINGS.MinimumPassGap,
            SettleDelay = QUICK_SETTINGS.SettleDelay,
            QuietWriteAge = HALF_AN_HOUR
        });

        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);
        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);

        Assert.False(FindFile(first, TIME_FILE_PATH).IsReusable);
        Assert.Equal(DATABASE_FILE_COUNT + 1, second.Result.ReadFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AFileWrittenWhileTheCaptureRunsIsReadInsteadOfTakenOver()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        CapturedArchive first = CaptureInto(new SaveCapturer(QUICK_SETTINGS), workspace, "first.zip", source: null);
        string chunkFilePath = Path.Combine(workspace.SaveDirectoryPath, CHUNK_PATH);
        byte[] newContent = TestWorkspace.RandomBytes(new Random(53), (int)FindFile(first, CHUNK_PATH).Length);
        Exception? writeFailure = null;

        // The write lands between the two listings, after the file was chosen to be taken over and before that choice is checked.
        Thread writer = new(() =>
        {
            try
            {
                Thread.Sleep(WRITE_DELAY);
                File.WriteAllBytes(chunkFilePath, newContent);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                writeFailure = exception;
            }
        });
        SaveCapturer slowCapturer = new(new SaveCaptureSettings { MinimumPassGap = TimeSpan.FromSeconds(1.5), SettleDelay = QUICK_SETTINGS.SettleDelay });

        writer.Start();
        CapturedArchive second = CaptureInto(slowCapturer, workspace, "second.zip", first.Source);
        writer.Join();

        Assert.Null(writeFailure);
        Assert.Equal(1, second.Result.ChangedDuringCaptureCount);
        Assert.Equal(DATABASE_FILE_COUNT + 1, second.Result.ReadFileCount);
        Assert.False(FindFile(second, CHUNK_PATH).IsReusable);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AFileCreatedAnewIsReadAgainEvenWithItsOldWriteTimeAndLength()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        SaveCapturer capturer = new(QUICK_SETTINGS);
        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);

        File.SetCreationTimeUtc(Path.Combine(workspace.SaveDirectoryPath, CHUNK_PATH), DateTime.UtcNow - HALF_AN_HOUR);

        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);

        Assert.Equal(DATABASE_FILE_COUNT + 1, second.Result.ReadFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AFileRenamedInCaseOnlyIsReadUnderItsNewName()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        SaveCapturer capturer = new(QUICK_SETTINGS);
        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);

        File.Move(Path.Combine(workspace.SaveDirectoryPath, TIME_FILE_PATH), Path.Combine(workspace.SaveDirectoryPath, TIME_FILE_PATH.ToUpperInvariant()));

        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);

        Assert.Equal(DATABASE_FILE_COUNT + 1, second.Result.ReadFileCount);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AFilePackedStraightFromDiskIsTakenOverLikeAnyOther()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        int fileCount = CountSaveFiles(workspace);

        // The sample's map_meta.bin and its database are both larger than this, so both go from disk to archive.
        SaveCapturer capturer = new(new SaveCaptureSettings
        {
            MinimumPassGap = QUICK_SETTINGS.MinimumPassGap,
            SettleDelay = QUICK_SETTINGS.SettleDelay,
            LargeFileThresholdBytes = 100_000
        });

        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);
        CapturedArchive second = CaptureInto(capturer, workspace, "second.zip", first.Source);

        Assert.Equal(ZIP64_VERSION_NEEDED, FindFile(first, LARGE_FILE_PATH).Header.VersionNeeded);
        Assert.Equal((DATABASE_FILE_COUNT, fileCount - DATABASE_FILE_COUNT), (second.Result.ReadFileCount, second.Result.ReusedFileCount));
        ArchiveAssert.HoldsExactlyTheFolder(first.ArchivePath, workspace.SaveDirectoryPath);
        ArchiveAssert.HoldsExactlyTheFolder(second.ArchivePath, workspace.SaveDirectoryPath);
    }

    [Fact]
    public void AnEarlierCaptureWhosePackedBytesChangedIsNotTakenOver()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        workspace.MarkEverySaveFileWrittenLongAgo();
        SaveCapturer capturer = new(QUICK_SETTINGS);
        CapturedArchive first = CaptureInto(capturer, workspace, "first.zip", source: null);
        IndexedEntry chunkEntry = first.Result.Index.CreatePathMap()[CHUNK_PATH];

        ArchiveAssert.FlipByte(first.ArchivePath, chunkEntry.EntryOffset + chunkEntry.File.HeaderLength + (chunkEntry.File.CompressedLength / 2));

        Assert.Throws<ReuseSourceException>(() => CaptureInto(capturer, workspace, "second.zip", first.Source));
    }

    private static CapturedArchive CaptureInto(SaveCapturer capturer, TestWorkspace workspace, string archiveName, ReuseSource? source)
    {
        string archivePath = Path.Combine(workspace.RootPath, archiveName);
        CaptureResult captureResult;

        using (FileStream archiveFile = new(archivePath, FileMode.Create, FileAccess.ReadWrite))
        using (ArchiveWriter archiveWriter = new(archiveFile, CompressionLevel.Fastest))
        {
            captureResult = capturer.Capture(workspace.SaveDirectoryPath, archiveWriter, source, CancellationToken.None);
            archiveWriter.Finish();
        }

        FileInfo archiveInfo = new(archivePath);
        return new CapturedArchive(archivePath, captureResult, new ReuseSource(archivePath, archiveInfo.Length, archiveInfo.LastWriteTimeUtc, captureResult.Index));
    }

    private static ArchivedFile FindFile(CapturedArchive capturedArchive, string relativePath) =>
        capturedArchive.Result.Index.CreatePathMap()[relativePath].File;

    private static int CountSaveFiles(TestWorkspace workspace) =>
        Directory.EnumerateFiles(workspace.SaveDirectoryPath, "*", SearchOption.AllDirectories).Count();

    private sealed record CapturedArchive(string ArchivePath, CaptureResult Result, ReuseSource Source);
}
