namespace BetterSaves.GameIntegration;

public static class SaveUsageInspector
{
    /// <summary>
    /// Windows refuses this while a program has the file open for writing, and the game can still delete the file meanwhile.
    /// </summary>
    internal const FileShare PROBE_SHARE = FileShare.Read | FileShare.Delete;

    private const string DATABASE_SEARCH_PATTERN = "*.db";

    /// <summary>
    /// The game keeps its databases open while a save is loaded.
    /// </summary>
    public static bool IsSaveOpen(string saveDirectoryPath) => FindOpenDatabases(saveDirectoryPath).Length > 0;

    /// <summary>
    /// Can be empty for a save that is open, since Windows cannot always tell.
    /// </summary>
    public static List<FileUserInfo> FindProcessesWithOpenFiles(string saveDirectoryPath) =>
        FileUsageProbe.FindProcessesUsing(FindOpenDatabases(saveDirectoryPath));

    private static string[] FindOpenDatabases(string saveDirectoryPath)
    {
        if (!FileUsageProbe.IsSupported || !Directory.Exists(saveDirectoryPath))
        {
            return [];
        }

        try
        {
            return Array.FindAll(Directory.GetFiles(saveDirectoryPath, DATABASE_SEARCH_PATTERN), IsOpenForWriting);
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
