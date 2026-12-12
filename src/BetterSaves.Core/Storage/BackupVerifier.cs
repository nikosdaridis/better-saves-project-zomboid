using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BetterSaves.Capture;
using BetterSaves.Configuration;
using BetterSaves.Domain;

namespace BetterSaves.Storage;

public sealed record BackupVerification
{
    public required bool IsValid { get; init; }

    public string? Problem { get; init; }

    public BackupManifest? Manifest { get; init; }
}

public static class BackupVerifier
{
    /// <summary>
    /// Windows keeps the handle that renamed a new archive open a moment longer, so a reader must share delete access with it.
    /// </summary>
    internal const FileShare ARCHIVE_READ_SHARE = FileShare.Read | FileShare.Delete;

    internal const string SAVE_PICTURE_ENTRY_NAME = "thumb.png";

    private const int READ_CHUNK_BYTES = 1024 * 1024;
    private const char ARCHIVE_SEPARATOR = '/';

    public static BackupVerification Verify(string backupFilePath, CancellationToken cancellationToken)
    {
        try
        {
            using FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, ARCHIVE_READ_SHARE, READ_CHUNK_BYTES, FileOptions.SequentialScan);
            using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);

            return VerifyArchive(archive, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            return new BackupVerification { IsValid = false, Problem = $"The archive cannot be read: {exception.Message}" };
        }
    }

    /// <summary>
    /// Files taken over from an earlier backup are not unpacked again, since their packed bytes were checked while they were copied.
    /// </summary>
    internal static BackupVerification VerifyNewArchive(string backupFilePath, CaptureResult captureResult, CancellationToken cancellationToken)
    {
        try
        {
            using FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, ARCHIVE_READ_SHARE, READ_CHUNK_BYTES, FileOptions.SequentialScan);
            using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);

            return VerifyAgainstCapture(archive, captureResult, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            return new BackupVerification { IsValid = false, Problem = $"The archive cannot be read: {exception.Message}" };
        }
    }

    public static BackupManifest? TryReadManifest(string backupFilePath)
    {
        try
        {
            using FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, ARCHIVE_READ_SHARE);
            using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);
            ZipArchiveEntry? manifestEntry = archive.GetEntry(BackupManifest.ARCHIVE_ENTRY_NAME);

            return manifestEntry is null ? null : ReadManifest(manifestEntry);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static ArchiveSummary ReadSummary(string backupFilePath)
    {
        try
        {
            using FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, ARCHIVE_READ_SHARE);
            using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);
            ZipArchiveEntry? manifestEntry = archive.GetEntry(BackupManifest.ARCHIVE_ENTRY_NAME);
            ZipArchiveEntry? pictureEntry = archive.GetEntry(SAVE_PICTURE_ENTRY_NAME);

            return new ArchiveSummary(
                manifestEntry is null ? null : ReadManifest(manifestEntry),
                pictureEntry is null ? null : new SavePicture(pictureEntry.LastWriteTime.ToUniversalTime(), pictureEntry.Length));
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            return new ArchiveSummary(Manifest: null, Picture: null);
        }
    }

    internal static bool IsDirectoryEntry(ZipArchiveEntry archiveEntry) =>
        archiveEntry.FullName.EndsWith(ARCHIVE_SEPARATOR);

    internal static bool IsMetadataEntry(ZipArchiveEntry archiveEntry) =>
        archiveEntry.FullName.StartsWith(BackupManifest.ARCHIVE_METADATA_PREFIX, StringComparison.Ordinal);

    private static BackupVerification VerifyArchive(ZipArchive archive, CancellationToken cancellationToken)
    {
        byte[] readChunk = ArrayPool<byte>.Shared.Rent(READ_CHUNK_BYTES);

        try
        {
            using ContentDigest digest = new();
            using IncrementalHash fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> contentHash = stackalloc byte[ContentDigest.HASH_SIZE_BYTES];
            BackupManifest? manifest = null;
            int fileCount = 0;
            long totalBytes = 0;

            foreach (ZipArchiveEntry archiveEntry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (archiveEntry.FullName == BackupManifest.ARCHIVE_ENTRY_NAME)
                {
                    manifest = ReadManifest(archiveEntry);
                    continue;
                }

                if (IsMetadataEntry(archiveEntry) || IsDirectoryEntry(archiveEntry))
                {
                    continue;
                }

                long fileLength = 0;

                using (Stream entryStream = archiveEntry.Open())
                {
                    int readCount;

                    while ((readCount = entryStream.Read(readChunk, 0, READ_CHUNK_BYTES)) > 0)
                    {
                        fileHash.AppendData(readChunk.AsSpan(0, readCount));
                        fileLength += readCount;
                    }
                }

                fileHash.GetHashAndReset(contentHash);
                digest.Append(archiveEntry.FullName, fileLength, contentHash);
                fileCount++;
                totalBytes += fileLength;
            }

            return Compare(manifest, fileCount, totalBytes, digest.GetHexAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(readChunk);
        }
    }

    private static BackupVerification VerifyAgainstCapture(ZipArchive archive, CaptureResult captureResult, CancellationToken cancellationToken)
    {
        List<IndexedEntry> writtenEntries = captureResult.Index.Entries;
        byte[] readChunk = ArrayPool<byte>.Shared.Rent(READ_CHUNK_BYTES);

        try
        {
            using ContentDigest digest = new();
            using IncrementalHash fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> contentHash = stackalloc byte[ContentDigest.HASH_SIZE_BYTES];
            BackupManifest? manifest = null;
            ArchiveIndex? storedIndex = null;
            int fileCount = 0;
            long totalBytes = 0;

            foreach (ZipArchiveEntry archiveEntry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (archiveEntry.FullName == BackupManifest.ARCHIVE_ENTRY_NAME)
                {
                    manifest = ReadManifest(archiveEntry);
                    continue;
                }

                if (archiveEntry.FullName == ArchiveIndex.ARCHIVE_ENTRY_NAME)
                {
                    storedIndex = ArchiveIndex.Read(archiveEntry);
                    continue;
                }

                if (IsMetadataEntry(archiveEntry) || IsDirectoryEntry(archiveEntry))
                {
                    continue;
                }

                if (fileCount == writtenEntries.Count)
                {
                    return new BackupVerification { IsValid = false, Problem = $"The archive holds {archiveEntry.FullName}, more files than were written into it." };
                }

                ArchivedFile writtenFile = writtenEntries[fileCount].File;

                if (archiveEntry.FullName != writtenFile.RelativePath
                    || archiveEntry.Length != writtenFile.Length
                    || archiveEntry.CompressedLength != writtenFile.CompressedLength
                    || archiveEntry.Crc32 != writtenFile.Checksum)
                {
                    return new BackupVerification { IsValid = false, Problem = $"The entry {archiveEntry.FullName} is not the file {writtenFile.RelativePath} that was written there." };
                }

                if (captureResult.FreshEntryFlags[fileCount])
                {
                    HashContent(archiveEntry, readChunk, fileHash, contentHash);

                    if (!contentHash.SequenceEqual(writtenFile.ContentHash))
                    {
                        return new BackupVerification { IsValid = false, Problem = $"The packed content of {archiveEntry.FullName} is not the content that was read." };
                    }
                }

                digest.Append(archiveEntry.FullName, writtenFile.Length, writtenFile.ContentHash);
                fileCount++;
                totalBytes += writtenFile.Length;
            }

            if (fileCount != writtenEntries.Count)
            {
                return new BackupVerification { IsValid = false, Problem = $"The archive holds {fileCount} of the {writtenEntries.Count} files written into it." };
            }

            if (!IsSameIndex(storedIndex, captureResult.Index))
            {
                return new BackupVerification { IsValid = false, Problem = "The index stored in the archive is missing or does not list the files the archive holds." };
            }

            return Compare(manifest, fileCount, totalBytes, digest.GetHexAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(readChunk);
        }
    }

    private static void HashContent(ZipArchiveEntry archiveEntry, byte[] readChunk, IncrementalHash fileHash, Span<byte> contentHash)
    {
        using Stream entryStream = archiveEntry.Open();
        int readCount;

        while ((readCount = entryStream.Read(readChunk, 0, READ_CHUNK_BYTES)) > 0)
        {
            fileHash.AppendData(readChunk.AsSpan(0, readCount));
        }

        fileHash.GetHashAndReset(contentHash);
    }

    private static bool IsSameIndex(ArchiveIndex? storedIndex, ArchiveIndex writtenIndex)
    {
        if (storedIndex is null || storedIndex.Entries.Count != writtenIndex.Entries.Count)
        {
            return false;
        }

        for (int entryIndex = 0; entryIndex < writtenIndex.Entries.Count; entryIndex++)
        {
            IndexedEntry storedEntry = storedIndex.Entries[entryIndex];
            IndexedEntry writtenEntry = writtenIndex.Entries[entryIndex];

            if (storedEntry.EntryOffset != writtenEntry.EntryOffset
                || storedEntry.File.RelativePath != writtenEntry.File.RelativePath
                || storedEntry.File.IsReusable != writtenEntry.File.IsReusable
                || !storedEntry.File.CompressedHash.AsSpan().SequenceEqual(writtenEntry.File.CompressedHash))
            {
                return false;
            }
        }

        return true;
    }

    private static BackupVerification Compare(BackupManifest? manifest, int fileCount, long totalBytes, string contentDigest)
    {
        if (manifest is null)
        {
            return new BackupVerification { IsValid = false, Problem = "The archive has no manifest. It was not finished, or it is not a Better Saves backup." };
        }

        if (manifest.FileCount != fileCount || manifest.TotalBytes != totalBytes)
        {
            return new BackupVerification
            {
                IsValid = false,
                Manifest = manifest,
                Problem = $"The archive holds {fileCount} files with {totalBytes} bytes, but its manifest lists {manifest.FileCount} files with {manifest.TotalBytes} bytes."
            };
        }

        if (!string.Equals(manifest.ContentDigest, contentDigest, StringComparison.OrdinalIgnoreCase))
        {
            return new BackupVerification { IsValid = false, Manifest = manifest, Problem = "The content of the archive does not match the digest in its manifest." };
        }

        return new BackupVerification { IsValid = true, Manifest = manifest };
    }

    private static BackupManifest? ReadManifest(ZipArchiveEntry manifestEntry)
    {
        using Stream manifestStream = manifestEntry.Open();
        return JsonSerializer.Deserialize(manifestStream, BetterSavesJsonContext.Default.BackupManifest);
    }
}
