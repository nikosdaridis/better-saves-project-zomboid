namespace BetterSaves.GameIntegration;

public static class SaveUsageInspector
{
    /// <summary>
    /// It asks about the top level only, where the game keeps its player and vehicle databases open while a save is loaded.
    /// </summary>
    public static List<FileUserInfo> FindProcessesWithOpenFiles(string saveDirectoryPath)
    {
        if (!FileUsageProbe.IsSupported || !Directory.Exists(saveDirectoryPath))
        {
            return [];
        }

        try
        {
            return FileUsageProbe.FindProcessesUsing(Directory.GetFiles(saveDirectoryPath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
