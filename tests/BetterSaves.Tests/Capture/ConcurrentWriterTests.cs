using System.Buffers.Binary;
using System.IO.Compression;
using BetterSaves.Capture;

namespace BetterSaves.Tests.Capture;

/// <summary>
/// These tests run alone, since a busy processor can hold a writer up for longer than their waits of a few milliseconds.
/// </summary>
[CollectionDefinition(NAME, DisableParallelization = true)]
public sealed class TimingSensitiveTests
{
    public const string NAME = "Timing sensitive";
}

[Collection(TimingSensitiveTests.NAME)]
public sealed class ConcurrentWriterTests
{
    private const int CHUNK_FILE_COUNT = 60;
    private const int STILL_FILE_COUNT = 20;
    private const int CAPTURE_COUNT = 6;
    private const int HEADER_BYTES = 8;
    private const int MINIMUM_CONTENT_BYTES = 2_000;
    private const int CONTENT_BYTES_RANGE = 30_000;
    private const int DATABASE_PAGE_COUNT = 16;
    private const int DATABASE_PAGE_BYTES = 1_024;
    private const int JOURNAL_BYTES = 512;
    private const string DATABASE_FILE_NAME = "players.db";
    private const string JOURNAL_FILE_NAME = "players.db-journal";

    // A file the writer left alone for a tenth of a second may be taken over, so taking over races the writer too.
    private static readonly SaveCaptureSettings CAPTURE_SETTINGS = new()
    {
        MinimumPassGap = TimeSpan.FromMilliseconds(40),
        SettleDelay = TimeSpan.FromMilliseconds(15),
        MaximumSettleRounds = 2_000,
        QuietWriteAge = TimeSpan.FromMilliseconds(100)
    };

    private static readonly TimeSpan STILL_FILE_AGE = TimeSpan.FromHours(1);

    [Fact]
    public void NoHalfWrittenFileEverReachesAnArchive()
    {
        using TestWorkspace workspace = new();
        string[] chunkFilePaths = new string[CHUNK_FILE_COUNT];

        for (int fileIndex = 0; fileIndex < CHUNK_FILE_COUNT; fileIndex++)
        {
            chunkFilePaths[fileIndex] = workspace.WriteSaveFile(Path.Combine("map", (fileIndex % 6).ToString(), $"{fileIndex}.bin"), CreateSelfCheckingContent(version: 0, fileIndex));
        }

        for (int fileIndex = 0; fileIndex < STILL_FILE_COUNT; fileIndex++)
        {
            string stillFilePath = workspace.WriteSaveFile(Path.Combine("still", $"{fileIndex}.bin"), CreateSelfCheckingContent(version: 0, CHUNK_FILE_COUNT + fileIndex));
            File.SetLastWriteTimeUtc(stillFilePath, DateTime.UtcNow - STILL_FILE_AGE);
        }

        string databaseFilePath = workspace.WriteSaveFile(DATABASE_FILE_NAME, CreateDatabase(transactionId: 0));
        string journalFilePath = workspace.WriteSaveFile(JOURNAL_FILE_NAME, []);

        using CancellationTokenSource stopWriters = new();
        List<Exception> writerFailures = [];
        Thread chunkWriter = new(() => RewriteChunksUntilStopped(chunkFilePaths, writerFailures, stopWriters.Token));
        Thread databaseWriter = new(() => RunTransactionsUntilStopped(databaseFilePath, journalFilePath, writerFailures, stopWriters.Token));
        chunkWriter.Start();
        databaseWriter.Start();

        SaveCapturer capturer = new(CAPTURE_SETTINGS);
        int changedDuringCaptureTotal = 0;
        int reusedFileTotal = 0;
        ReuseSource? previousCapture = null;

        try
        {
            for (int captureIndex = 0; captureIndex < CAPTURE_COUNT; captureIndex++)
            {
                string archivePath = Path.Combine(workspace.RootPath, $"capture-{captureIndex}.zip");
                CaptureResult captureResult;

                using (FileStream archiveFile = new(archivePath, FileMode.Create, FileAccess.ReadWrite))
                using (ArchiveWriter archiveWriter = new(archiveFile, CompressionLevel.Fastest))
                {
                    captureResult = capturer.Capture(workspace.SaveDirectoryPath, archiveWriter, previousCapture, CancellationToken.None);
                    archiveWriter.Finish();
                }

                changedDuringCaptureTotal += captureResult.ChangedDuringCaptureCount;
                reusedFileTotal += captureResult.ReusedFileCount;

                using (FileStream archiveFile = File.OpenRead(archivePath))
                {
                    AssertEveryArchivedFileIsWhole(archiveFile, captureResult.FileCount);
                }

                FileInfo archiveInfo = new(archivePath);
                previousCapture = new ReuseSource(archivePath, archiveInfo.Length, archiveInfo.LastWriteTimeUtc, captureResult.Index);
            }
        }
        finally
        {
            stopWriters.Cancel();
            chunkWriter.Join();
            databaseWriter.Join();
        }

        Assert.Empty(writerFailures);
        Assert.True(changedDuringCaptureTotal > 0, "No file changed during any capture, so the test did not exercise the race.");
        Assert.True(reusedFileTotal >= STILL_FILE_COUNT * (CAPTURE_COUNT - 1), $"Only {reusedFileTotal} files were taken over from the capture before.");
    }

    private static void AssertEveryArchivedFileIsWhole(Stream archiveBytes, int expectedFileCount)
    {
        using ZipArchive archive = new(archiveBytes, ZipArchiveMode.Read);
        byte[]? databaseContent = null;
        byte[]? journalContent = null;
        int fileCount = 0;

        foreach (ZipArchiveEntry archiveEntry in archive.Entries)
        {
            using Stream entryStream = archiveEntry.Open();
            using MemoryStream contentStream = new();
            entryStream.CopyTo(contentStream);
            byte[] content = contentStream.ToArray();
            fileCount++;

            if (archiveEntry.FullName == DATABASE_FILE_NAME)
            {
                databaseContent = content;
            }
            else if (archiveEntry.FullName == JOURNAL_FILE_NAME)
            {
                journalContent = content;
            }
            else
            {
                Assert.True(IsWholeSelfCheckingContent(content), $"{archiveEntry.FullName} was archived half-written ({content.Length} bytes).");
            }
        }

        Assert.Equal(expectedFileCount, fileCount);
        Assert.NotNull(databaseContent);
        Assert.NotNull(journalContent);
        Assert.Equal(DATABASE_PAGE_COUNT * DATABASE_PAGE_BYTES, databaseContent.Length);

        // SQLite rolls back from a journal with content, so only with an empty journal must every page carry the same transaction.
        if (journalContent.Length == 0)
        {
            int firstPageTransactionId = BinaryPrimitives.ReadInt32LittleEndian(databaseContent);

            for (int pageIndex = 1; pageIndex < DATABASE_PAGE_COUNT; pageIndex++)
            {
                Assert.Equal(firstPageTransactionId, BinaryPrimitives.ReadInt32LittleEndian(databaseContent.AsSpan(pageIndex * DATABASE_PAGE_BYTES)));
            }
        }
    }

    private static void RewriteChunksUntilStopped(string[] chunkFilePaths, List<Exception> writerFailures, CancellationToken stopToken)
    {
        Random random = new(7);
        int version = 0;

        try
        {
            while (!stopToken.IsCancellationRequested)
            {
                version++;
                int fileIndex = random.Next(chunkFilePaths.Length);
                byte[] content = CreateSelfCheckingContent(version, fileIndex);
                int firstPartLength = random.Next(1, content.Length);

                using (FileStream chunkFile = new(chunkFilePaths[fileIndex], FileMode.Create, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0))
                {
                    chunkFile.Write(content, 0, firstPartLength);
                    Thread.SpinWait(random.Next(20_000));
                    chunkFile.Write(content, firstPartLength, content.Length - firstPartLength);
                }

                if (version % 4 == 0)
                {
                    Thread.Sleep(1);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lock (writerFailures)
            {
                writerFailures.Add(exception);
            }
        }
    }

    private static void RunTransactionsUntilStopped(string databaseFilePath, string journalFilePath, List<Exception> writerFailures, CancellationToken stopToken)
    {
        Random random = new(11);
        byte[] page = new byte[DATABASE_PAGE_BYTES];
        byte[] journalContent = new byte[JOURNAL_BYTES];
        int transactionId = 0;

        try
        {
            using FileStream databaseFile = new(databaseFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, bufferSize: 0);
            using FileStream journalFile = new(journalFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, bufferSize: 0);

            while (!stopToken.IsCancellationRequested)
            {
                transactionId++;

                journalFile.Position = 0;
                journalFile.Write(journalContent);
                journalFile.Flush();

                for (int pageIndex = 0; pageIndex < DATABASE_PAGE_COUNT; pageIndex++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(page, transactionId);
                    databaseFile.Position = pageIndex * DATABASE_PAGE_BYTES;
                    databaseFile.Write(page);

                    if (pageIndex % 5 == 0)
                    {
                        Thread.SpinWait(random.Next(30_000));
                    }
                }

                journalFile.SetLength(0);
                Thread.Sleep(random.Next(5, 40));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lock (writerFailures)
            {
                writerFailures.Add(exception);
            }
        }
    }

    private static byte[] CreateDatabase(int transactionId)
    {
        byte[] database = new byte[DATABASE_PAGE_COUNT * DATABASE_PAGE_BYTES];

        for (int pageIndex = 0; pageIndex < DATABASE_PAGE_COUNT; pageIndex++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(database.AsSpan(pageIndex * DATABASE_PAGE_BYTES), transactionId);
        }

        return database;
    }

    private static byte[] CreateSelfCheckingContent(int version, int fileIndex)
    {
        int length = MINIMUM_CONTENT_BYTES + (((version * 7919) + (fileIndex * 104_729)) % CONTENT_BYTES_RANGE);
        byte[] content = new byte[length];

        BinaryPrimitives.WriteInt32LittleEndian(content, version);
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(sizeof(int)), length);

        for (int byteIndex = HEADER_BYTES; byteIndex < length; byteIndex++)
        {
            content[byteIndex] = ExpectedByte(version, byteIndex);
        }

        return content;
    }

    private static bool IsWholeSelfCheckingContent(ReadOnlySpan<byte> content)
    {
        if (content.Length < HEADER_BYTES)
        {
            return false;
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(content);

        if (BinaryPrimitives.ReadInt32LittleEndian(content[sizeof(int)..]) != content.Length)
        {
            return false;
        }

        for (int byteIndex = HEADER_BYTES; byteIndex < content.Length; byteIndex++)
        {
            if (content[byteIndex] != ExpectedByte(version, byteIndex))
            {
                return false;
            }
        }

        return true;
    }

    private static byte ExpectedByte(int version, int byteIndex) => unchecked((byte)((version * 31) + (byteIndex * 17)));
}
