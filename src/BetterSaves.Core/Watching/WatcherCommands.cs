namespace BetterSaves.Watching;

public static class WatcherCommands
{
    private const string STOP_FILE_NAME = "stop.request";

    public static void RequestStop(string commandDirectoryPath)
    {
        Directory.CreateDirectory(commandDirectoryPath);

        try
        {
            File.WriteAllText(GetStopFilePath(commandDirectoryPath), string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another request is being written or taken right now, and one is enough.
        }
    }

    public static bool IsStopRequested(string commandDirectoryPath) => File.Exists(GetStopFilePath(commandDirectoryPath));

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
