namespace BetterSaves.GameIntegration;

public static class SaveUsageInspector
{
    /// <summary>
    /// Windows refuses this while a program has the file open for writing, and the game can still delete the file meanwhile.
    /// </summary>
    internal const FileShare PROBE_SHARE = FileShare.Read | FileShare.Delete;

    private const string DATABASE_SEARCH_PATTERN = "*.db";

    /// <summary>
    /// The game keeps its databases open while a save is loaded, and Windows is only asked about those that are.
    /// </summary>
    public static List<FileUserInfo> FindProcessesWithOpenFiles(string saveDirectoryPath)
    {
        if (!FileUsageProbe.IsSupported || !Directory.Exists(saveDirectoryPath))
        {
            return [];
        }

        try
        {
            string[] databaseFilePaths = Directory.GetFiles(saveDirectoryPath, DATABASE_SEARCH_PATTERN);

            return FileUsageProbe.FindProcessesUsing(Array.FindAll(databaseFilePaths, IsOpenForWriting));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsOpenForWriting(string filePath)
    {
        try
        {
            File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, PROBE_SHARE).Dispose();
            return false;
        }
        catch (IOException exception) when (exception is not (FileNotFoundException or DirectoryNotFoundException))
        {
            return true;
        }
    }
}
