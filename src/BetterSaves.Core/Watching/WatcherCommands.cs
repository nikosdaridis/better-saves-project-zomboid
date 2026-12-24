using BetterSaves.Domain;

namespace BetterSaves.Watching;

public static class WatcherCommands
{
    private const string STOP_FILE_NAME = "stop.request";
    private const string BACKUP_NOW_FILE_NAME = "backup-now.request";

    public static void RequestStop(string commandDirectoryPath) =>
        WriteRequest(commandDirectoryPath, STOP_FILE_NAME, string.Empty);

    /// <summary>
    /// Null means the save that was written to last.
    /// </summary>
    public static void RequestBackupNow(string commandDirectoryPath, SaveIdentity? identity) =>
        WriteRequest(commandDirectoryPath, BACKUP_NOW_FILE_NAME, identity?.ToString() ?? string.Empty);

    public static bool TryTakeStop(string commandDirectoryPath) =>
        TryTakeRequest(commandDirectoryPath, STOP_FILE_NAME, out _);

    /// <summary>
    /// An empty <paramref name="saveText"/> means the save that was written to last.
    /// </summary>
    public static bool TryTakeBackupNow(string commandDirectoryPath, out string saveText) =>
        TryTakeRequest(commandDirectoryPath, BACKUP_NOW_FILE_NAME, out saveText);

    private static void WriteRequest(string commandDirectoryPath, string fileName, string content)
    {
        Directory.CreateDirectory(commandDirectoryPath);
        File.WriteAllText(Path.Combine(commandDirectoryPath, fileName), content);
    }

    private static bool TryTakeRequest(string commandDirectoryPath, string fileName, out string content)
    {
        string requestFilePath = Path.Combine(commandDirectoryPath, fileName);
        content = string.Empty;

        try
        {
            if (!File.Exists(requestFilePath))
            {
                return false;
            }

            content = File.ReadAllText(requestFilePath).Trim();
            File.Delete(requestFilePath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The command line tool is still writing it, so the next look takes it.
            return false;
        }
    }
}
