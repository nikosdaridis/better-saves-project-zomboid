using System.Diagnostics;

namespace BetterSaves.Infrastructure;

public interface IFileExplorer
{
    void ShowDirectory(string directoryPath);

    /// <summary>
    /// Opens the file's folder with the file selected.
    /// </summary>
    void ShowFile(string filePath);
}

/// <summary>
/// Its methods throw <see cref="System.ComponentModel.Win32Exception"/> when Windows does not start File Explorer.
/// </summary>
public sealed class WindowsFileExplorer : IFileExplorer
{
    private const string EXPLORER_FILE_NAME = "explorer.exe";
    private const string SELECT_SWITCH = "/select,";

    public void ShowDirectory(string directoryPath) => StartExplorer(Quote(directoryPath));

    public void ShowFile(string filePath) => StartExplorer(SELECT_SWITCH + Quote(filePath));

    // A path on Windows cannot hold a quotation mark, so quotes around it keep it whole.
    private static string Quote(string path) => $"\"{path}\"";

    private static void StartExplorer(string arguments)
    {
        // The full path keeps another program of that name from starting, and the shell keeps the helper's handles from being inherited.
        string explorerFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), EXPLORER_FILE_NAME);
        ProcessStartInfo startInfo = new(explorerFilePath, arguments) { UseShellExecute = true };

        Process.Start(startInfo)?.Dispose();
    }
}
