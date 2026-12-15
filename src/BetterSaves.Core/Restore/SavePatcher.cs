using System.Text;

namespace BetterSaves.Restore;

internal sealed record SavePatchJournal(string SafetyBackupFileName, SavePatchSteps Steps);

/// <summary>
/// Every change can be made again without harm, so a rewrite that was cut off is finished by running <see cref="Apply"/> again from the start.
/// </summary>
internal static class SavePatcher
{
    public const string JOURNAL_FILE_NAME = "patch.txt";

    private const string JOURNAL_HEADER = "Better Saves go-back, layout 1";
    private const string JOURNAL_END = "end";
    private const string SAFETY_BACKUP_PREFIX = "safety ";
    private const string REMOVE_PREFIX = "remove ";
    private const string PRUNE_PREFIX = "prune ";
    private const string FOLDER_PREFIX = "folder ";
    private const char LINE_END = '\n';
    private const char ARCHIVE_SEPARATOR = '/';
    private const int CHANGE_ATTEMPT_COUNT = 10;

    private static readonly TimeSpan CHANGE_RETRY_DELAY = TimeSpan.FromMilliseconds(100);

    public static void WriteJournal(string journalFilePath, string safetyBackupFileName, SavePatchSteps steps)
    {
        StringBuilder journal = new();
        journal.Append(JOURNAL_HEADER).Append(LINE_END);
        journal.Append(SAFETY_BACKUP_PREFIX).Append(safetyBackupFileName).Append(LINE_END);
        AppendLines(journal, REMOVE_PREFIX, steps.RemovedPaths);
        AppendLines(journal, PRUNE_PREFIX, steps.PrunedDirectoryPaths);
        AppendLines(journal, FOLDER_PREFIX, steps.EmptyDirectoryPaths);

        // The last line tells a whole journal from one that a power cut ended while it was written.
        journal.Append(JOURNAL_END).Append(LINE_END);

        using FileStream journalFile = new(journalFilePath, FileMode.Create, FileAccess.Write, FileShare.None);
        journalFile.Write(Encoding.UTF8.GetBytes(journal.ToString()));

        // It must be on the disk, not only in the system cache, before the first change to the save.
        journalFile.Flush(flushToDisk: true);
    }

    public static SavePatchJournal? ReadJournal(string journalFilePath)
    {
        string[] lines = File.ReadAllLines(journalFilePath, Encoding.UTF8);

        if (lines.Length < 3 || lines[0] != JOURNAL_HEADER || !lines[1].StartsWith(SAFETY_BACKUP_PREFIX, StringComparison.Ordinal) || lines[^1] != JOURNAL_END)
        {
            return null;
        }

        List<string> removedPaths = [];
        List<string> prunedDirectoryPaths = [];
        List<string> emptyDirectoryPaths = [];

        for (int lineIndex = 2; lineIndex < lines.Length - 1; lineIndex++)
        {
            string line = lines[lineIndex];

            if (line.StartsWith(REMOVE_PREFIX, StringComparison.Ordinal))
            {
                removedPaths.Add(line[REMOVE_PREFIX.Length..]);
            }
            else if (line.StartsWith(PRUNE_PREFIX, StringComparison.Ordinal))
            {
                prunedDirectoryPaths.Add(line[PRUNE_PREFIX.Length..]);
            }
            else if (line.StartsWith(FOLDER_PREFIX, StringComparison.Ordinal))
            {
                emptyDirectoryPaths.Add(line[FOLDER_PREFIX.Length..]);
            }
            else
            {
                return null;
            }
        }

        return new SavePatchJournal(lines[1][SAFETY_BACKUP_PREFIX.Length..], new SavePatchSteps(removedPaths, prunedDirectoryPaths, emptyDirectoryPaths));
    }

    public static (int RemovedFileCount, int WrittenFileCount) Apply(
        string saveDirectoryPath,
        string restoredDirectoryPath,
        SavePatchSteps steps,
        Action<int>? afterEachChange)
    {
        string saveRootPath = BackupUnpacker.ToRootPath(saveDirectoryPath);
        HashSet<string> emptyDirectorySet = new(steps.EmptyDirectoryPaths, StringComparer.OrdinalIgnoreCase);
        int changeCount = 0;
        int removedFileCount = 0;

        foreach (string removedPath in steps.RemovedPaths)
        {
            string filePath = BackupUnpacker.ResolveInside(saveRootPath, removedPath);

            // A rewrite that is being finished may have removed it already.
            if (File.Exists(filePath))
            {
                RetryBriefly(filePath, static path => DeleteFile(path));
                removedFileCount++;
            }

            afterEachChange?.Invoke(++changeCount);
        }

        // Before any file is moved in, since a folder in the way of a file of the backup must be gone by then.
        foreach (string removedPath in steps.RemovedPaths)
        {
            PruneUpwards(saveRootPath, GetParentPath(removedPath), emptyDirectorySet);
        }

        foreach (string prunedDirectoryPath in steps.PrunedDirectoryPaths)
        {
            PruneUpwards(saveRootPath, prunedDirectoryPath, emptyDirectorySet);
        }

        int writtenFileCount = 0;

        if (Directory.Exists(restoredDirectoryPath))
        {
            string? lastCreatedDirectoryPath = null;

            // Listed whole before the first move, because every move takes a file out of the folder being listed.
            foreach (string unpackedFilePath in Directory.GetFiles(restoredDirectoryPath, "*", SearchOption.AllDirectories))
            {
                string targetPath = Path.Combine(saveDirectoryPath, Path.GetRelativePath(restoredDirectoryPath, unpackedFilePath));
                string? targetDirectoryPath = Path.GetDirectoryName(targetPath);

                if (targetDirectoryPath is not null && targetDirectoryPath != lastCreatedDirectoryPath)
                {
                    Directory.CreateDirectory(targetDirectoryPath);
                    lastCreatedDirectoryPath = targetDirectoryPath;
                }

                RetryBriefly((SourcePath: unpackedFilePath, TargetPath: targetPath), static paths => MoveFileOver(paths.SourcePath, paths.TargetPath));
                writtenFileCount++;
                afterEachChange?.Invoke(++changeCount);
            }
        }

        foreach (string emptyDirectoryPath in steps.EmptyDirectoryPaths)
        {
            Directory.CreateDirectory(BackupUnpacker.ResolveInside(saveRootPath, emptyDirectoryPath));
        }

        return (removedFileCount, writtenFileCount);
    }

    public static void MoveDirectory(string sourcePath, string targetPath)
    {
        string? targetParentPath = Path.GetDirectoryName(targetPath);

        if (!string.IsNullOrEmpty(targetParentPath))
        {
            Directory.CreateDirectory(targetParentPath);
        }

        RetryBriefly((SourcePath: sourcePath, TargetPath: targetPath), static paths => Directory.Move(paths.SourcePath, paths.TargetPath));
    }

    private static void AppendLines(StringBuilder journal, string prefix, List<string> values)
    {
        foreach (string value in values)
        {
            journal.Append(prefix).Append(value).Append(LINE_END);
        }
    }

    private static void PruneUpwards(string saveRootPath, string relativeDirectoryPath, HashSet<string> emptyDirectorySet)
    {
        string currentPath = relativeDirectoryPath;

        while (currentPath.Length > 0 && !emptyDirectorySet.Contains(currentPath))
        {
            string directoryPath = BackupUnpacker.ResolveInside(saveRootPath, currentPath);

            // A folder that is gone already, removed by an earlier attempt, can still leave its parent to clear.
            if (Directory.Exists(directoryPath))
            {
                if (Directory.EnumerateFileSystemEntries(directoryPath).Any())
                {
                    return;
                }

                RetryBriefly(directoryPath, static path => Directory.Delete(path));
            }

            currentPath = GetParentPath(currentPath);
        }
    }

    private static string GetParentPath(string relativePath)
    {
        int separatorIndex = relativePath.LastIndexOf(ARCHIVE_SEPARATOR);
        return separatorIndex < 0 ? string.Empty : relativePath[..separatorIndex];
    }

    private static void DeleteFile(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (UnauthorizedAccessException) when (IsReadOnly(filePath))
        {
            File.SetAttributes(filePath, File.GetAttributes(filePath) & ~FileAttributes.ReadOnly);
            File.Delete(filePath);
        }
    }

    private static void MoveFileOver(string sourcePath, string targetPath)
    {
        try
        {
            File.Move(sourcePath, targetPath, overwrite: true);
        }
        catch (UnauthorizedAccessException) when (IsReadOnly(targetPath))
        {
            File.SetAttributes(targetPath, File.GetAttributes(targetPath) & ~FileAttributes.ReadOnly);
            File.Move(sourcePath, targetPath, overwrite: true);
        }
    }

    private static bool IsReadOnly(string filePath) =>
        File.Exists(filePath) && (File.GetAttributes(filePath) & FileAttributes.ReadOnly) != 0;

    private static void RetryBriefly<TState>(TState state, Action<TState> change)
    {
        for (int attemptNumber = 1; ; attemptNumber++)
        {
            try
            {
                change(state);
                return;
            }
            catch (Exception exception) when ((exception is IOException or UnauthorizedAccessException) && attemptNumber < CHANGE_ATTEMPT_COUNT)
            {
                Thread.Sleep(CHANGE_RETRY_DELAY);
            }
        }
    }
}
