using System.Globalization;
using System.IO.Compression;
using BetterSaves.Capture;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Storage;

namespace BetterSaves.Restore;

/// <summary>
/// The empty folders are the backup's, to be made in the save, and the pruned ones are the save's, which the backup does not hold.
/// </summary>
internal sealed record SavePatchSteps(List<string> RemovedPaths, List<string> PrunedDirectoryPaths, List<string> EmptyDirectoryPaths);

internal sealed record SavePatchPlan(List<int> WrittenPositions, int KeptFileCount, SavePatchSteps Steps);

/// <summary>
/// The archive stays open until the restore is done, so a backup that retention deletes meanwhile can still be read to the end.
/// </summary>
internal sealed class RestorePatch : IDisposable
{
    private const int ARCHIVE_BUFFER_BYTES = 1024 * 1024;
    private const char ARCHIVE_SEPARATOR = '/';

    private readonly FileStream _archiveFile;
    private readonly ZipArchive _archive;
    private readonly List<IndexedEntry> _entries;
    private readonly Dictionary<string, int> _positionMap;
    private readonly HashSet<string> _emptyDirectorySet;
    private readonly bool[] _unpackedFlags;

    private RestorePatch(FileStream archiveFile, ZipArchive archive, List<IndexedEntry> entries, Dictionary<string, int> positionMap, List<string> emptyDirectoryPaths)
    {
        _archiveFile = archiveFile;
        _archive = archive;
        _entries = entries;
        _positionMap = positionMap;
        _emptyDirectorySet = new HashSet<string>(emptyDirectoryPaths, StringComparer.OrdinalIgnoreCase);
        _unpackedFlags = new bool[entries.Count];
        EmptyDirectoryPaths = emptyDirectoryPaths;
    }

    public int FileCount => _entries.Count;

    public List<string> EmptyDirectoryPaths { get; }

    public static RestorePatch? TryOpen(string archivePath, BackupManifest manifest, out string fullUnpackReason)
    {
        FileStream? archiveFile = null;
        ZipArchive? archive = null;

        try
        {
            archiveFile = new FileStream(archivePath, FileMode.Open, FileAccess.Read, BackupVerifier.ARCHIVE_READ_SHARE, ARCHIVE_BUFFER_BYTES);
            archive = new ZipArchive(archiveFile, ZipArchiveMode.Read);
            ZipArchiveEntry? indexEntry = archive.GetEntry(ArchiveIndex.ARCHIVE_ENTRY_NAME);

            if (indexEntry is null)
            {
                fullUnpackReason = "it was made before backups listed their files";
            }
            else
            {
                List<IndexedEntry> entries = ArchiveIndex.Read(indexEntry).Entries;
                Dictionary<string, int> positionMap = new(entries.Count, StringComparer.OrdinalIgnoreCase);
                List<string> emptyDirectoryPaths = [];
                string? problem = FindManifestMismatch(entries, manifest) ?? FindDirectoryMismatch(archive, entries, positionMap, emptyDirectoryPaths);

                if (problem is null)
                {
                    fullUnpackReason = string.Empty;
                    return new RestorePatch(archiveFile, archive, entries, positionMap, emptyDirectoryPaths);
                }

                fullUnpackReason = problem;
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            fullUnpackReason = $"its list of files cannot be read: {exception.Message}";
        }

        archive?.Dispose();
        archiveFile?.Dispose();
        return null;
    }

    public SavePatchPlan Plan(SaveFolderListing listing)
    {
        bool[] keptFlags = new bool[_entries.Count];
        int keptFileCount = 0;
        List<string> removedPaths = [];

        foreach (SaveFileEntry savedFile in listing.Files)
        {
            if (!_positionMap.TryGetValue(savedFile.RelativePath, out int position))
            {
                removedPaths.Add(savedFile.RelativePath);
                continue;
            }

            // A name that differs from the backup's in case only is the same file to Windows, so the backup's copy replaces it.
            if (_entries[position].File.StandsFor(savedFile.RelativePath, savedFile.Stamp))
            {
                keptFlags[position] = true;
                keptFileCount++;
            }
        }

        List<int> writtenPositions = new(_entries.Count - keptFileCount);

        for (int position = 0; position < _entries.Count; position++)
        {
            if (!keptFlags[position])
            {
                writtenPositions.Add(position);
            }
        }

        List<string> prunedDirectoryPaths = [];

        foreach (string emptyDirectoryEntryName in listing.EmptyDirectoryPaths)
        {
            string emptyDirectoryPath = emptyDirectoryEntryName.TrimEnd(ARCHIVE_SEPARATOR);

            if (!_emptyDirectorySet.Contains(emptyDirectoryPath))
            {
                prunedDirectoryPaths.Add(emptyDirectoryPath);
            }
        }

        return new SavePatchPlan(writtenPositions, keptFileCount, new SavePatchSteps(removedPaths, prunedDirectoryPaths, EmptyDirectoryPaths));
    }

    public UnpackedFiles UnpackMissing(SavePatchPlan plan, string restoredDirectoryPath, int writerCount, Action<int>? reportPercent, CancellationToken cancellationToken)
    {
        List<ArchivedFile> missingFiles = [];
        long missingByteCount = 0;

        foreach (int position in plan.WrittenPositions)
        {
            if (!_unpackedFlags[position])
            {
                ArchivedFile file = _entries[position].File;
                missingFiles.Add(file);
                missingByteCount += file.Length;
            }
        }

        WorkProgress progress = new(missingFiles.Count, missingByteCount, BackupUnpacker.FILE_COST_BYTES);
        Action? onProgress = progress.CreatePercentReporter(reportPercent);
        onProgress?.Invoke();

        UnpackedFiles unpackedFiles = BackupUnpacker.UnpackFiles(_archive, missingFiles, restoredDirectoryPath, writerCount, progress, onProgress, cancellationToken);

        foreach (int position in plan.WrittenPositions)
        {
            _unpackedFlags[position] = true;
        }

        reportPercent?.Invoke(WorkProgress.FULL_PERCENT);
        return unpackedFiles;
    }

    /// <summary>
    /// The patcher moves every file of the folder into the save, so the folder must hold exactly what the newer plan writes.
    /// </summary>
    public void DropUnneeded(SavePatchPlan plan, string restoredDirectoryPath)
    {
        bool[] writtenFlags = new bool[_entries.Count];

        foreach (int position in plan.WrittenPositions)
        {
            writtenFlags[position] = true;
        }

        string restoredRootPath = BackupUnpacker.ToRootPath(restoredDirectoryPath);

        for (int position = 0; position < _entries.Count; position++)
        {
            if (_unpackedFlags[position] && !writtenFlags[position])
            {
                File.Delete(BackupUnpacker.ResolveInside(restoredRootPath, _entries[position].File.RelativePath));
                _unpackedFlags[position] = false;
            }
        }
    }

    public void Dispose()
    {
        _archive.Dispose();
        _archiveFile.Dispose();
    }

    private static string? FindManifestMismatch(List<IndexedEntry> entries, BackupManifest manifest)
    {
        if (entries.Count != manifest.FileCount)
        {
            return string.Create(CultureInfo.InvariantCulture, $"its list names {entries.Count} files where its manifest names {manifest.FileCount}");
        }

        using ContentDigest digest = new();
        long totalBytes = 0;

        foreach (IndexedEntry entry in entries)
        {
            digest.Append(entry.File.RelativePath, entry.File.Length, entry.File.ContentHash);
            totalBytes += entry.File.Length;
        }

        if (totalBytes != manifest.TotalBytes || !string.Equals(digest.GetHexAndReset(), manifest.ContentDigest, StringComparison.OrdinalIgnoreCase))
        {
            return "its list of files does not match its manifest";
        }

        return null;
    }

    /// <summary>
    /// Also fills <paramref name="positionMap"/> and <paramref name="emptyDirectoryPaths"/> on the way.
    /// </summary>
    private static string? FindDirectoryMismatch(ZipArchive archive, List<IndexedEntry> entries, Dictionary<string, int> positionMap, List<string> emptyDirectoryPaths)
    {
        int position = 0;

        foreach (ZipArchiveEntry archiveEntry in archive.Entries)
        {
            if (BackupVerifier.IsMetadataEntry(archiveEntry))
            {
                continue;
            }

            if (BackupVerifier.IsDirectoryEntry(archiveEntry))
            {
                string directoryPath = archiveEntry.FullName.TrimEnd(ARCHIVE_SEPARATOR);

                if (!BackupUnpacker.IsPlainRelativePath(directoryPath))
                {
                    return $"its archive holds a folder no save can have: {archiveEntry.FullName}";
                }

                emptyDirectoryPaths.Add(directoryPath);
                continue;
            }

            if (position == entries.Count)
            {
                return $"its archive holds {archiveEntry.FullName}, which its list does not name";
            }

            ArchivedFile file = entries[position].File;

            if (!string.Equals(archiveEntry.FullName, file.RelativePath, StringComparison.Ordinal)
                || archiveEntry.Length != file.Length
                || archiveEntry.Crc32 != file.Checksum)
            {
                return $"its archive holds {archiveEntry.FullName} where its list names {file.RelativePath}";
            }

            if (!BackupUnpacker.IsPlainRelativePath(file.RelativePath) || !positionMap.TryAdd(file.RelativePath, position))
            {
                return $"its list names {file.RelativePath}, which no save can hold";
            }

            position++;
        }

        if (position != entries.Count)
        {
            return string.Create(CultureInfo.InvariantCulture, $"its archive holds {position} of the {entries.Count} files its list names");
        }

        return null;
    }
}
