using System.Diagnostics;
using BetterSaves.GameIntegration;

namespace BetterSaves.Updating;

public interface IWindowsInstaller
{
    /// <summary>
    /// An installation would end that program in the middle of a restore.
    /// </summary>
    bool IsCommandLineProgramRunning { get; }

    /// <summary>
    /// Returns the exit code of Windows Installer.
    /// </summary>
    Task<int> InstallAsync(string installerFilePath);
}

public sealed class WindowsInstaller : IWindowsInstaller
{
    internal const string COMMAND_LINE_PROCESS_NAME = "BetterSaves";

    private const string PROGRAMS_DIRECTORY_NAME = "Programs";
    private const string INSTALL_DIRECTORY_NAME = "BetterSaves";
    private const string INSTALLER_PROGRAM_FILE_NAME = "msiexec.exe";
    private const string INSTALL_SWITCH = "/i";
    private const string WITHOUT_WINDOW_SWITCH = "/qn";
    private const string WITHOUT_RESTART_SWITCH = "/norestart";

    public bool IsCommandLineProgramRunning => GameProcessProbe.Find(COMMAND_LINE_PROCESS_NAME) is not null;

    internal static string InstallDirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PROGRAMS_DIRECTORY_NAME, INSTALL_DIRECTORY_NAME);

    /// <summary>
    /// False for a portable copy, which an installation does not replace.
    /// </summary>
    public static bool IsInstalled(string programDirectoryPath) =>
        string.Equals(Path.TrimEndingDirectorySeparator(programDirectoryPath), InstallDirectoryPath, StringComparison.OrdinalIgnoreCase);

    public async Task<int> InstallAsync(string installerFilePath)
    {
        // The full path keeps another program of that name from starting, and the shell keeps the helper's handles from being inherited.
        string programFilePath = Path.Combine(Environment.SystemDirectory, INSTALLER_PROGRAM_FILE_NAME);
        ProcessStartInfo startInfo = new(programFilePath, [INSTALL_SWITCH, installerFilePath, WITHOUT_WINDOW_SWITCH, WITHOUT_RESTART_SWITCH]) { UseShellExecute = true };

        using Process installation = Process.Start(startInfo) ?? throw new InvalidOperationException("Windows Installer did not start.");
        await installation.WaitForExitAsync();

        return installation.ExitCode;
    }
}
