using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BetterSaves.Capture;

namespace BetterSaves.Tests.Capture;

public sealed class ArchiveWriterTests
{
    // The checksum every zip tool computes for the nine digits.
    private const uint CHECK_VALUE_OF_DIGITS = 0xCBF43926;
    private const int ENTRY_COUNT_BEYOND_SIXTEEN_BITS = 70_000;
    private const int LARGE_FILE_BYTES = 3 * 1024 * 1024;
    private const string DIRECTORY_NAME = "radio/data/";
    private const string METADATA_NAME = ".better-saves/manifest.json";

    // Where ArchiveIndex.cs writes these when the first file is map_t.bin.
    private const int INDEX_START_OFFSET = 0;
    private const int INDEX_LAYOUT_OFFSET = 4;
    private const int INDEX_COUNT_HIGH_BYTE_OFFSET = 11;
    private const int FIRST_LENGTH_HIGH_BYTE_OFFSET = 30;
    private const byte HIGHEST_BIT = 0x80;

    private static readonly long LAST_WRITE_UTC_TICKS = new DateTime(2026, 12, 2, 10, 30, 14, DateTimeKind.Utc).Ticks;

    [Fact]
    public void TheChecksumIsTheOneTheZipFormatKeeps()
    {
        byte[] content = TestWorkspace.RandomBytes(new Random(3), 100_003);

        Assert.Equal(0u, Crc32.Compute([]));
        Assert.Equal(CHECK_VALUE_OF_DIGITS, Crc32.Compute("123456789"u8));
        Assert.Equal(Crc32.Compute(content), Crc32.Append(Crc32.Append(0, content.AsSpan(0, 7)), content.AsSpan(7)));

        using MemoryStream archiveBytes = new();

        using (ZipArchive archive = new(archiveBytes, ZipArchiveMode.Create, leaveOpen: true))
        using (Stream entryStream = archive.CreateEntry("file.bin").Open())
        {
            entryStream.Write(content);
        }

        archiveBytes.Position = 0;
        using ZipArchive readArchive = new(archiveBytes, ZipArchiveMode.Read);
        ZipArchiveEntry? archiveEntry = readArchive.GetEntry("file.bin");

        Assert.NotNull(archiveEntry);
        Assert.Equal(archiveEntry.Crc32, Crc32.Compute(content));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKindOfEntryOpensInTheZipClassesOfDotNet(bool useZip64Everywhere)
    {
        Random random = new(5);
        Dictionary<string, byte[]> contentMap = new(StringComparer.Ordinal)
        {
            ["map_t.bin"] = TestWorkspace.RandomBytes(random, 566),
            ["empty.bin"] = [],
            ["map/1200/800.bin"] = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("zombie ", 30_000))),
            ["Größe/über.bin"] = TestWorkspace.RandomBytes(random, 4_000)
        };

        using MemoryStream archiveBytes = new();

        using (ArchiveWriter archiveWriter = new(archiveBytes, CompressionLevel.Fastest, useZip64Everywhere))
        {
            foreach ((string relativePath, byte[] content) in contentMap)
            {
                WriteFile(archiveWriter, relativePath, content);
            }

            archiveWriter.WriteDirectory(DIRECTORY_NAME, LAST_WRITE_UTC_TICKS);
            archiveWriter.WriteMetadata(METADATA_NAME, "{}"u8, LAST_WRITE_UTC_TICKS);
            archiveWriter.Finish();
        }

        archiveBytes.Position = 0;
        using ZipArchive archive = new(archiveBytes, ZipArchiveMode.Read);
        DateTime expectedLocalTime = new DateTime(LAST_WRITE_UTC_TICKS, DateTimeKind.Utc).ToLocalTime();

        Assert.Equal(contentMap.Count + 2, archive.Entries.Count);
        Assert.NotNull(archive.GetEntry(DIRECTORY_NAME));
        Assert.Equal("{}"u8.ToArray(), ArchiveAssert.ReadContent(archive.GetEntry(METADATA_NAME)));

        foreach ((string relativePath, byte[] content) in contentMap)
        {
            ZipArchiveEntry? archiveEntry = archive.GetEntry(relativePath);

            Assert.NotNull(archiveEntry);
            Assert.Equal(content, ArchiveAssert.ReadContent(archiveEntry));
            Assert.Equal(Crc32.Compute(content), archiveEntry.Crc32);
            Assert.Equal(expectedLocalTime.Ticks, archiveEntry.LastWriteTime.DateTime.Ticks);
        }
    }

    [Fact]
    public void AFileTakenOverIsTheSameEntryInTheNewArchive()
    {
        using TestWorkspace workspace = new();
        Random random = new(7);
        byte[] keptContent = TestWorkspace.RandomBytes(random, 50_000);
        byte[] otherContent = TestWorkspace.RandomBytes(random, 9_000);
        byte[] newContent = TestWorkspace.RandomBytes(random, 1_000);
        string firstArchivePath = Path.Combine(workspace.RootPath, "first.zip");
        string secondArchivePath = Path.Combine(workspace.RootPath, "second.zip");
        List<IndexedEntry> firstEntries = WriteArchive(firstArchivePath, ("other.bin", otherContent), ("kept.bin", keptContent));

        using (FileStream sourceFile = File.OpenRead(firstArchivePath))
        using (FileStream targetFile = new(secondArchivePath, FileMode.Create, FileAccess.ReadWrite))
        using (ArchiveWriter archiveWriter = new(targetFile, CompressionLevel.Fastest))
        {
            WriteFile(archiveWriter, "new.bin", newContent);
            IndexedEntry copiedEntry = archiveWriter.CopyFile(sourceFile, firstEntries[1]);
            archiveWriter.Finish();

            Assert.Same(firstEntries[1].File, copiedEntry.File);
            Assert.NotEqual(firstEntries[1].EntryOffset, copiedEntry.EntryOffset);
        }

        using ZipArchive archive = ZipFile.OpenRead(secondArchivePath);

        Assert.Equal(2, archive.Entries.Count);
        Assert.Equal(keptContent, ArchiveAssert.ReadContent(archive.GetEntry("kept.bin")));
        Assert.Equal(newContent, ArchiveAssert.ReadContent(archive.GetEntry("new.bin")));
    }

    [Fact]
    public void PackedBytesThatChangedSinceAreNotTakenOver()
    {
        using TestWorkspace workspace = new();
        string firstArchivePath = Path.Combine(workspace.RootPath, "first.zip");
        List<IndexedEntry> firstEntries = WriteArchive(firstArchivePath, ("chunk.bin", TestWorkspace.RandomBytes(new Random(11), 40_000)));
        IndexedEntry damagedEntry = firstEntries[0];

        ArchiveAssert.FlipByte(firstArchivePath, damagedEntry.EntryOffset + damagedEntry.File.HeaderLength + (damagedEntry.File.CompressedLength / 2));

        Assert.Throws<ReuseSourceException>(() => CopyInto(Path.Combine(workspace.RootPath, "second.zip"), firstArchivePath, damagedEntry));
    }

    [Fact]
    public void AnIndexThatPointsAtAnotherEntryIsNotFollowed()
    {
        using TestWorkspace workspace = new();
        Random random = new(13);
        string firstArchivePath = Path.Combine(workspace.RootPath, "first.zip");
        List<IndexedEntry> firstEntries = WriteArchive(firstArchivePath, ("a.bin", TestWorkspace.RandomBytes(random, 3_000)), ("b.bin", TestWorkspace.RandomBytes(random, 3_000)));
        IndexedEntry misplacedEntry = firstEntries[0] with { EntryOffset = firstEntries[1].EntryOffset };

        Assert.Throws<ReuseSourceException>(() => CopyInto(Path.Combine(workspace.RootPath, "second.zip"), firstArchivePath, misplacedEntry));
    }

    [Fact]
    public void ALargeFileIsPackedStraightFromDiskAndCanBeTakenOverLater()
    {
        using TestWorkspace workspace = new();
        byte[] content = TestWorkspace.RandomBytes(new Random(17), LARGE_FILE_BYTES);
        string filePath = workspace.WriteSaveFile("vehicles.bin", content);
        string firstArchivePath = Path.Combine(workspace.RootPath, "first.zip");
        string secondArchivePath = Path.Combine(workspace.RootPath, "second.zip");
        IndexedEntry largeEntry;

        using (FileStream archiveFile = new(firstArchivePath, FileMode.Create, FileAccess.ReadWrite))
        using (ArchiveWriter archiveWriter = new(archiveFile, CompressionLevel.Fastest))
        {
            largeEntry = archiveWriter.WriteFileFromDisk("vehicles.bin", filePath, StampOf(content), LAST_WRITE_UTC_TICKS, isReusable: true, content.Length, SHA256.HashData(content));
            archiveWriter.Finish();
        }

        Assert.Equal(SHA256.HashData(content), largeEntry.File.ContentHash);

        using (ZipArchive firstArchive = ZipFile.OpenRead(firstArchivePath))
        {
            ZipArchiveEntry? archiveEntry = firstArchive.GetEntry("vehicles.bin");

            Assert.NotNull(archiveEntry);
            Assert.Equal(content, ArchiveAssert.ReadContent(archiveEntry));
            Assert.Equal(Crc32.Compute(content), archiveEntry.Crc32);
        }

        CopyInto(secondArchivePath, firstArchivePath, largeEntry);

        using ZipArchive secondArchive = ZipFile.OpenRead(secondArchivePath);
        Assert.Equal(content, ArchiveAssert.ReadContent(secondArchive.GetEntry("vehicles.bin")));
    }

    [Fact]
    public void ALargeFileThatChangedAfterItWasReadVoidsTheArchive()
    {
        using TestWorkspace workspace = new();
        byte[] content = TestWorkspace.RandomBytes(new Random(19), LARGE_FILE_BYTES);
        string filePath = workspace.WriteSaveFile("vehicles.bin", content);
        byte[] hashReadBefore = SHA256.HashData(TestWorkspace.RandomBytes(new Random(23), LARGE_FILE_BYTES));

        using MemoryStream archiveBytes = new();
        using ArchiveWriter archiveWriter = new(archiveBytes, CompressionLevel.Fastest);

        Assert.Throws<CaptureUnstableException>(() =>
            archiveWriter.WriteFileFromDisk("vehicles.bin", filePath, StampOf(content), LAST_WRITE_UTC_TICKS, isReusable: true, content.Length, hashReadBefore));
    }

    [Fact]
    public void TheIndexReadsBackAsItWasWritten()
    {
        using MemoryStream archiveBytes = new();
        List<IndexedEntry> entries = [];
        Random random = new(29);

        using (ArchiveWriter archiveWriter = new(archiveBytes, CompressionLevel.Fastest))
        {
            entries.Add(WriteFile(archiveWriter, "map_t.bin", TestWorkspace.RandomBytes(random, 566)));
            entries.Add(WriteFile(archiveWriter, "map/1200/800.bin", TestWorkspace.RandomBytes(random, 9_000), isReusable: false));
            entries.Add(WriteFile(archiveWriter, "Größe/über.bin", []));
            archiveWriter.Finish();
        }

        byte[] indexBytes = new ArchiveIndex(entries).ToBytes();
        ArchiveIndex parsedIndex = ArchiveIndex.Parse(indexBytes);

        Assert.Equal(entries.Count, parsedIndex.Entries.Count);

        for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
        {
            IndexedEntry writtenEntry = entries[entryIndex];
            IndexedEntry parsedEntry = parsedIndex.Entries[entryIndex];

            Assert.Equal(writtenEntry.EntryOffset, parsedEntry.EntryOffset);
            Assert.Equal(writtenEntry.File.RelativePath, parsedEntry.File.RelativePath);
            Assert.Equal(writtenEntry.File.Length, parsedEntry.File.Length);
            Assert.Equal(writtenEntry.File.ListedStamp, parsedEntry.File.ListedStamp);
            Assert.Equal(writtenEntry.File.IsReusable, parsedEntry.File.IsReusable);
            Assert.Equal(writtenEntry.File.ContentHash, parsedEntry.File.ContentHash);
            Assert.Equal(writtenEntry.File.Checksum, parsedEntry.File.Checksum);
            Assert.Equal(writtenEntry.File.CompressedLength, parsedEntry.File.CompressedLength);
            Assert.Equal(writtenEntry.File.CompressedHash, parsedEntry.File.CompressedHash);
            Assert.Equal(writtenEntry.File.Header, parsedEntry.File.Header);
            Assert.Equal(writtenEntry.File.HeaderLength, parsedEntry.File.HeaderLength);
        }

        Assert.Throws<InvalidDataException>(() => ArchiveIndex.Parse(indexBytes.AsSpan(0, indexBytes.Length - 1)));
        Assert.Throws<InvalidDataException>(() => ArchiveIndex.Parse("not an index of a backup"u8));
    }

    [Theory]
    [InlineData(INDEX_START_OFFSET, "does not start the way an index does")]
    [InlineData(INDEX_LAYOUT_OFFSET, "which this version cannot read")]
    [InlineData(INDEX_COUNT_HIGH_BYTE_OFFSET, "more than its")]
    [InlineData(FIRST_LENGTH_HIGH_BYTE_OFFSET, "an impossible record for map_t.bin")]
    public void AnIndexThatCannotBeTrueIsRefused(int changedByteOffset, string expectedProblem)
    {
        using MemoryStream archiveBytes = new();
        using ArchiveWriter archiveWriter = new(archiveBytes, CompressionLevel.Fastest);
        byte[] indexBytes = new ArchiveIndex([WriteFile(archiveWriter, "map_t.bin", [1, 2, 3])]).ToBytes();
        InvalidDataException trailingBytesProblem = Assert.Throws<InvalidDataException>(() => ArchiveIndex.Parse([.. indexBytes, 0]));

        indexBytes[changedByteOffset] ^= HIGHEST_BIT;
        InvalidDataException problem = Assert.Throws<InvalidDataException>(() => ArchiveIndex.Parse(indexBytes));

        Assert.Contains("1 bytes after its last record", trailingBytesProblem.Message, StringComparison.Ordinal);
        Assert.Contains(expectedProblem, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArchiveOfMoreEntriesThanSixteenBitsCountOpensWithAllOfThem()
    {
        byte[] emptyHash = SHA256.HashData([]);
        using MemoryStream archiveBytes = new();

        using (ArchiveWriter archiveWriter = new(archiveBytes, CompressionLevel.Fastest))
        {
            for (int entryIndex = 0; entryIndex < ENTRY_COUNT_BEYOND_SIXTEEN_BITS; entryIndex++)
            {
                archiveWriter.WriteFile($"map/{entryIndex / 1_000}/{entryIndex}.bin", [], emptyHash, StampOf([]), LAST_WRITE_UTC_TICKS, isReusable: true);
            }

            archiveWriter.Finish();
        }

        archiveBytes.Position = 0;
        using ZipArchive archive = new(archiveBytes, ZipArchiveMode.Read);

        Assert.Equal(ENTRY_COUNT_BEYOND_SIXTEEN_BITS, archive.Entries.Count);
    }

    private static IndexedEntry WriteFile(ArchiveWriter archiveWriter, string relativePath, byte[] content, bool isReusable = true) =>
        archiveWriter.WriteFile(relativePath, content, SHA256.HashData(content), StampOf(content), LAST_WRITE_UTC_TICKS, isReusable);

    private static List<IndexedEntry> WriteArchive(string archivePath, params (string RelativePath, byte[] Content)[] files)
    {
        List<IndexedEntry> entries = [];

        using FileStream archiveFile = new(archivePath, FileMode.Create, FileAccess.ReadWrite);
        using ArchiveWriter archiveWriter = new(archiveFile, CompressionLevel.Fastest);

        foreach ((string relativePath, byte[] content) in files)
        {
            entries.Add(WriteFile(archiveWriter, relativePath, content));
        }

        archiveWriter.Finish();
        return entries;
    }

    private static void CopyInto(string targetArchivePath, string sourceArchivePath, IndexedEntry sourceEntry)
    {
        using FileStream sourceFile = File.OpenRead(sourceArchivePath);
        using FileStream targetFile = new(targetArchivePath, FileMode.Create, FileAccess.ReadWrite);
        using ArchiveWriter archiveWriter = new(targetFile, CompressionLevel.Fastest);

        archiveWriter.CopyFile(sourceFile, sourceEntry);
        archiveWriter.Finish();
    }

    private static FileStamp StampOf(byte[] content) => new(content.Length, LAST_WRITE_UTC_TICKS, LAST_WRITE_UTC_TICKS);
}
