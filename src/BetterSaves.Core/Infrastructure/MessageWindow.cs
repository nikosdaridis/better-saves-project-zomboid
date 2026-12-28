using System.Runtime.InteropServices;

namespace BetterSaves.Infrastructure;

public static partial class MessageWindow
{
    private const uint MB_ICONWARNING = 0x30;
    private const uint MB_ICONINFORMATION = 0x40;
    private const uint MB_SETFOREGROUND = 0x10000;

    /// <summary>
    /// Returns once the player has closed it.
    /// </summary>
    public static void Show(string title, string text, bool isWarning)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = MessageBoxW(0, text, title, MB_SETFOREGROUND | (isWarning ? MB_ICONWARNING : MB_ICONINFORMATION));
        }
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint ownerWindow, string text, string title, uint kind);
}
