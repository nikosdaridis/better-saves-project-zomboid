using System.IO.Compression;

namespace BetterSaves.Capture;

internal sealed class ReuseSource
{
    // The retention of another process may delete the backup while it lends its files, and the copy then fails cleanly.
    private const FileShare ARCHIVE_READ_SHARE = FileShare.Read | FileShare.Delete;
    private const int SOURCE_BUFFER_BYTES = 1024 * 1024;

    private Dictionary<string, IndexedEntry>? _entryMap;

    public ReuseSource(string archivePath, long archiveLength, DateTime archiveWrittenUtc, ArchiveIndex index)
    {
        ArchivePath = archivePath;
        ArchiveLength = archiveLength;
        ArchiveWrittenUtc = archiveWrittenUtc;
        Index = index;
    }

    public string ArchivePath { get; }

    public long ArchiveLength { get; }

    public DateTime ArchiveWrittenUtc { get; }

    public ArchiveIndex Index { get; }

    public Dictionary<string, IndexedEntry> EntryMap => _entryMap ??= Index.CreatePathMap();

    public bool Describes(string archivePath, long archiveLength, DateTime archiveWrittenUtc) =>
        string.Equals(ArchivePath, archivePath, StringComparison.OrdinalIgnoreCase)
        && ArchiveLength == archiveLength
        && ArchiveWrittenUtc == archiveWrittenUtc;

    public FileStream OpenArchive()
    {
        try
        {
            return new FileStream(ArchivePath, FileMode.Open, FileAccess.Read, ARCHIVE_READ_SHARE, SOURCE_BUFFER_BYTES, FileOptions.SequentialScan);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ReuseSourceException($"The backup {Path.GetFileName(ArchivePath)} cannot be opened: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Throws when the backup or its index cannot be read, and returns <see langword="null"/> only when it has no index.
    /// </summary>
    public static ReuseSource? TryLoad(string archivePath)
    {
        using FileStream archiveFile = new(archivePath, FileMode.Open, FileAccess.Read, ARCHIVE_READ_SHARE);
        FileInfo archiveInfo = new(archivePath);
        long archiveLength = archiveFile.Length;
        DateTime archiveWrittenUtc = archiveInfo.LastWriteTimeUtc;

        using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);
        ZipArchiveEntry? indexEntry = archive.GetEntry(ArchiveIndex.ARCHIVE_ENTRY_NAME);

        return indexEntry is null ? null : new ReuseSource(archivePath, archiveLength, archiveWrittenUtc, ArchiveIndex.Read(indexEntry));
    }
}
