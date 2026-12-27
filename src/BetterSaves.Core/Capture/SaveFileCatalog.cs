using System.IO.Enumeration;
using BetterSaves.Domain;

namespace BetterSaves.Capture;

/// <summary>
/// A replaced file gets a new creation time, which tells it apart even with the same length and write time.
/// </summary>
internal readonly record struct FileStamp(long Length, long LastWriteUtcTicks, long CreationUtcTicks)
{
    public static readonly FileStamp ABSENT = new(-1, 0, 0);
}

internal sealed record SaveFileEntry(string RelativePath, string FullPath, FileStamp Stamp);

internal sealed record SaveFolderListing(List<SaveFileEntry> Files, List<string> EmptyDirectoryPaths);

internal readonly record struct CaptureUnit(int FirstFileIndex, int FileCount);

internal sealed class SaveFileCatalog
{
    /// <summary>
    /// A database with all its companions in <see cref="DATABASE_COMPANION_SUFFIXES"/>.
    /// </summary>
    public const int MAXIMUM_UNIT_FILE_COUNT = 4;

    private const string DATABASE_FILE_EXTENSION = ".db";
    private const string TEMPORARY_FILE_EXTENSION = ".tmp";
    private const char ARCHIVE_SEPARATOR = '/';
    private const int INITIAL_PATH_BUFFER_LENGTH = 260;

    // A database is only consistent together with these files, which SQLite adds and removes as it works.
    private static readonly string[] DATABASE_COMPANION_SUFFIXES = ["-journal", "-wal", "-shm"];

    private SaveFileCatalog(List<SaveFileEntry> files, List<CaptureUnit> units, List<string> emptyDirectoryPaths)
    {
        Files = files;
        Units = units;
        EmptyDirectoryPaths = emptyDirectoryPaths;
    }

    public List<SaveFileEntry> Files { get; }

    public List<CaptureUnit> Units { get; }

    public List<string> EmptyDirectoryPaths { get; }

    public static SaveFileCatalog Build(string saveDirectoryPath)
    {
        List<SaveFileEntry> listedFiles = ListFiles(saveDirectoryPath);
        List<string> emptyDirectoryPaths = ListEmptyDirectories(saveDirectoryPath, listedFiles);

        // What the game wrote last it may write again, so it is read first.
        listedFiles.Sort(static (leftFile, rightFile) => rightFile.Stamp.LastWriteUtcTicks.CompareTo(leftFile.Stamp.LastWriteUtcTicks));

        Dictionary<string, SaveFileEntry> listedFileMap = new(listedFiles.Count, StringComparer.OrdinalIgnoreCase);
        HashSet<string> companionPathSet = new(StringComparer.OrdinalIgnoreCase);

        foreach (SaveFileEntry file in listedFiles)
        {
            listedFileMap[file.RelativePath] = file;

            if (IsDatabase(file))
            {
                foreach (string companionSuffix in DATABASE_COMPANION_SUFFIXES)
                {
                    companionPathSet.Add(file.RelativePath + companionSuffix);
                }
            }
        }

        List<SaveFileEntry> orderedFiles = new(listedFiles.Count + companionPathSet.Count);
        List<CaptureUnit> units = new(listedFiles.Count);

        foreach (SaveFileEntry file in listedFiles)
        {
            if (companionPathSet.Contains(file.RelativePath))
            {
                continue;
            }

            int firstFileIndex = orderedFiles.Count;
            orderedFiles.Add(file);

            if (IsDatabase(file))
            {
                foreach (string companionSuffix in DATABASE_COMPANION_SUFFIXES)
                {
                    // A missing companion is still listed, since SQLite may create it while the copy runs.
                    string companionPath = file.RelativePath + companionSuffix;
                    orderedFiles.Add(listedFileMap.TryGetValue(companionPath, out SaveFileEntry? listedCompanion)
                        ? listedCompanion
                        : new SaveFileEntry(companionPath, file.FullPath + companionSuffix, FileStamp.ABSENT));
                }
            }

            units.Add(new CaptureUnit(firstFileIndex, orderedFiles.Count - firstFileIndex));
        }

        return new SaveFileCatalog(orderedFiles, units, emptyDirectoryPaths);
    }

    public static SaveFolderListing ListFolder(string saveDirectoryPath)
    {
        if (!Directory.Exists(saveDirectoryPath))
        {
            return new SaveFolderListing([], []);
        }

        List<SaveFileEntry> listedFiles = ListFiles(saveDirectoryPath);
        return new SaveFolderListing(listedFiles, ListEmptyDirectories(saveDirectoryPath, listedFiles));
    }

    public FileStamp[] ListStampsAgain(string saveDirectoryPath)
    {
        FileStamp[] stamps = new FileStamp[Files.Count];
        Array.Fill(stamps, FileStamp.ABSENT);

        Dictionary<string, int> fileIndexMap = new(Files.Count, StringComparer.OrdinalIgnoreCase);

        for (int fileIndex = 0; fileIndex < Files.Count; fileIndex++)
        {
            fileIndexMap[Files[fileIndex].RelativePath] = fileIndex;
        }

        Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> fileIndexLookup = fileIndexMap.GetAlternateLookup<ReadOnlySpan<char>>();
        char[] pathBuffer = new char[INITIAL_PATH_BUFFER_LENGTH];

        // Paths are built in one buffer, so the listing makes no string per file.
        FileSystemEnumerable<bool> stampEnumerable = new(
            saveDirectoryPath,
            (ref FileSystemEntry entry) =>
            {
                if (fileIndexLookup.TryGetValue(BuildRelativePath(ref entry, ref pathBuffer), out int fileIndex))
                {
                    stamps[fileIndex] = ToStamp(ref entry);
                }

                return true;
            },
            CreateEnumerationOptions())
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory,
            ShouldRecursePredicate = ShouldRecurse
        };

        using IEnumerator<bool> stampEnumerator = stampEnumerable.GetEnumerator();

        while (stampEnumerator.MoveNext())
        {
            // Each step records a stamp, so the loop needs no body.
        }

        return stamps;
    }

    /// <summary>
    /// The game writes some of its files under such a name first and then deletes it.
    /// </summary>
    public static bool IsTemporary(SaveFileEntry file) =>
        file.RelativePath.EndsWith(TEMPORARY_FILE_EXTENSION, StringComparison.OrdinalIgnoreCase);

    private static bool IsDatabase(SaveFileEntry file) =>
        file.RelativePath.EndsWith(DATABASE_FILE_EXTENSION, StringComparison.OrdinalIgnoreCase);

    private static List<SaveFileEntry> ListFiles(string saveDirectoryPath)
    {
        FileSystemEnumerable<SaveFileEntry> fileEnumerable = new(
            saveDirectoryPath,
            static (ref FileSystemEntry entry) => new SaveFileEntry(ToRelativePath(ref entry), entry.ToFullPath(), ToStamp(ref entry)),
            CreateEnumerationOptions())
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory,
            ShouldRecursePredicate = ShouldRecurse
        };

        return [.. fileEnumerable];
    }

    private static List<string> ListEmptyDirectories(string saveDirectoryPath, List<SaveFileEntry> listedFiles)
    {
        FileSystemEnumerable<string> directoryEnumerable = new(
            saveDirectoryPath,
            static (ref FileSystemEntry entry) => ToRelativePath(ref entry),
            CreateEnumerationOptions())
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => entry.IsDirectory && !IsBackupRecord(ref entry),
            ShouldRecursePredicate = ShouldRecurse
        };

        HashSet<string> emptyDirectorySet = new(directoryEnumerable, StringComparer.OrdinalIgnoreCase);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> emptyDirectoryLookup = emptyDirectorySet.GetAlternateLookup<ReadOnlySpan<char>>();

        foreach (SaveFileEntry file in listedFiles)
        {
            // The walk stops at the first folder already cleared, so the pass stays linear in the file count.
            ReadOnlySpan<char> parentPath = GetParentPath(file.RelativePath);

            while (!parentPath.IsEmpty && emptyDirectoryLookup.Remove(parentPath))
            {
                parentPath = GetParentPath(parentPath);
            }
        }

        List<string> emptyDirectoryPaths = new(emptyDirectorySet.Count);

        foreach (string emptyDirectory in emptyDirectorySet)
        {
            emptyDirectoryPaths.Add(emptyDirectory + ARCHIVE_SEPARATOR);
        }

        emptyDirectoryPaths.Sort(StringComparer.Ordinal);
        return emptyDirectoryPaths;
    }

    private static ReadOnlySpan<char> GetParentPath(ReadOnlySpan<char> relativePath)
    {
        int separatorIndex = relativePath.LastIndexOf(ARCHIVE_SEPARATOR);
        return separatorIndex < 0 ? [] : relativePath[..separatorIndex];
    }

    private static EnumerationOptions CreateEnumerationOptions() => new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.None,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false
    };

    // A link to another folder could lead outside the save or back into it, so it is not followed.
    private static bool ShouldRecurse(ref FileSystemEntry entry) =>
        (entry.Attributes & FileAttributes.ReparsePoint) == 0 && !IsBackupRecord(ref entry);

    // A backup that a player unpacked by hand leaves its record in the save, and the next backup writes its own there.
    private static bool IsBackupRecord(ref FileSystemEntry entry) =>
        entry.FileName.Equals(BackupManifest.ARCHIVE_METADATA_DIRECTORY_NAME, StringComparison.OrdinalIgnoreCase);

    private static string ToRelativePath(ref FileSystemEntry entry)
    {
        ReadOnlySpan<char> relativeDirectory = GetRelativeDirectory(ref entry);

        return Path.Join(relativeDirectory, entry.FileName).Replace(Path.DirectorySeparatorChar, ARCHIVE_SEPARATOR);
    }

    private static ReadOnlySpan<char> GetRelativeDirectory(ref FileSystemEntry entry) =>
        entry.Directory[entry.RootDirectory.Length..]
            .TrimStart(Path.DirectorySeparatorChar)
            .TrimStart(Path.AltDirectorySeparatorChar);

    /// <summary>
    /// Builds the same path as <see cref="ToRelativePath"/> without making a string.
    /// </summary>
    private static ReadOnlySpan<char> BuildRelativePath(ref FileSystemEntry entry, ref char[] pathBuffer)
    {
        ReadOnlySpan<char> relativeDirectory = GetRelativeDirectory(ref entry);
        ReadOnlySpan<char> fileName = entry.FileName;
        int separatorLength = relativeDirectory.IsEmpty ? 0 : 1;
        int pathLength = relativeDirectory.Length + separatorLength + fileName.Length;

        if (pathBuffer.Length < pathLength)
        {
            pathBuffer = new char[Math.Max(pathLength, pathBuffer.Length * 2)];
        }

        Span<char> path = pathBuffer.AsSpan(0, pathLength);
        relativeDirectory.CopyTo(path);

        if (separatorLength > 0)
        {
            path[relativeDirectory.Length] = ARCHIVE_SEPARATOR;
        }

        fileName.CopyTo(path[(relativeDirectory.Length + separatorLength)..]);
        path.Replace(Path.DirectorySeparatorChar, ARCHIVE_SEPARATOR);
        return path;
    }

    private static FileStamp ToStamp(ref FileSystemEntry entry) =>
        new(entry.Length, entry.LastWriteTimeUtc.UtcTicks, entry.CreationTimeUtc.UtcTicks);
}
