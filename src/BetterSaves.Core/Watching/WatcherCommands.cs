namespace BetterSaves.Watching;

public static class WatcherCommands
{
    private const string STOP_FILE_NAME = "stop.request";

    public static void RequestStop(string commandDirectoryPath)
    {
        Directory.CreateDirectory(commandDirectoryPath);
        File.WriteAllText(GetStopFilePath(commandDirectoryPath), string.Empty);
    }

    public static bool TryTakeStop(string commandDirectoryPath)
    {
        string stopFilePath = GetStopFilePath(commandDirectoryPath);

        try
        {
            if (!File.Exists(stopFilePath))
            {
                return false;
            }

            File.Delete(stopFilePath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Whoever asks is still writing it, so the next look takes it.
            return false;
        }
    }

    private static string GetStopFilePath(string commandDirectoryPath) => Path.Combine(commandDirectoryPath, STOP_FILE_NAME);
}
