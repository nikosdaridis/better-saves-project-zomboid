using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BetterSaves.Cli;

internal static partial class ConsoleWindow
{
    private const uint ONLY_THIS_PROCESS = 1;

    /// <summary>
    /// True after a double click, whose window closes together with the program.
    /// </summary>
    public static bool IsOwn() =>
        OperatingSystem.IsWindows()
        && !Console.IsInputRedirected
        && !Console.IsOutputRedirected
        && GetConsoleProcessList(out _, ONLY_THIS_PROCESS) == ONLY_THIS_PROCESS;

    public static void WaitForKey()
    {
        Console.TreatControlCAsInput = true;

        // A key pressed earlier would close the window before the result can be read.
        while (Console.KeyAvailable)
        {
            Console.ReadKey(intercept: true);
        }

        Console.WriteLine();
        Console.Write("Press any key to close this window.");
        Console.ReadKey(intercept: true);
    }

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll")]
    private static partial uint GetConsoleProcessList(out uint processId, uint processIdCount);
}
