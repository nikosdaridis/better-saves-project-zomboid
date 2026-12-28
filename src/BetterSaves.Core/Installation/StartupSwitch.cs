using System.Buffers.Binary;
using System.Security;
using Microsoft.Win32;

namespace BetterSaves.Installation;

public interface IStartupSwitch
{
    /// <summary>
    /// Null when Windows does not say.
    /// </summary>
    bool? IsOn { get; }

    /// <summary>
    /// Throws <see cref="IOException"/> when Windows does not take the change.
    /// </summary>
    void Turn(bool isOn);
}

/// <summary>
/// Windows keeps this choice and the settings file does not, so Task Manager and the game always show the same.
/// </summary>
public sealed class WindowsStartupSwitch(string shortcutFilePath, string approvalKeyPath) : IStartupSwitch
{
    internal const string SHORTCUT_FILE_NAME = "Better Saves.lnk";

    private const string APPROVAL_KEY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
    private const int APPROVAL_LENGTH = 12;
    private const int SWITCHED_OFF_TIME_OFFSET = 4;
    private const byte ON_MARK = 2;
    private const byte OFF_MARK = 3;
    private const byte OFF_BIT = 1;

    private readonly string _shortcutFileName = Path.GetFileName(shortcutFilePath);

    public bool? IsOn
    {
        get
        {
            try
            {
                return File.Exists(shortcutFilePath) && !IsSwitchedOff();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                return null;
            }
        }
    }

    public static WindowsStartupSwitch CreateForInstalledCopy() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), SHORTCUT_FILE_NAME), APPROVAL_KEY_PATH);

    public void Turn(bool isOn)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new IOException("Only Windows starts programs from this folder.");
        }

        if (isOn && !File.Exists(shortcutFilePath))
        {
            throw new FileNotFoundException("The shortcut that Windows starts is gone.", shortcutFilePath);
        }

        // The same bytes that Task Manager writes.
        byte[] approval = new byte[APPROVAL_LENGTH];
        approval[0] = isOn ? ON_MARK : OFF_MARK;

        if (!isOn)
        {
            BinaryPrimitives.WriteInt64LittleEndian(approval.AsSpan(SWITCHED_OFF_TIME_OFFSET), DateTime.UtcNow.ToFileTimeUtc());
        }

        try
        {
            using RegistryKey approvals = Registry.CurrentUser.CreateSubKey(approvalKeyPath);
            approvals.SetValue(_shortcutFileName, approval, RegistryValueKind.Binary);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or SecurityException)
        {
            throw new IOException($"Windows refused the change: {exception.Message}", exception);
        }
    }

    private bool IsSwitchedOff()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using RegistryKey? approvals = Registry.CurrentUser.OpenSubKey(approvalKeyPath);
        return approvals?.GetValue(_shortcutFileName) is byte[] { Length: > 0 } approval && (approval[0] & OFF_BIT) != 0;
    }
}
