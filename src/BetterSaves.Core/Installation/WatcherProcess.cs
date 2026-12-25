using System.Diagnostics;
using BetterSaves.Configuration;
using BetterSaves.Watching;

namespace BetterSaves.Installation;

public static class WatcherProcess
{
    private static readonly TimeSpan POLL_INTERVAL = TimeSpan.FromMilliseconds(200);

    public static void Start(string watcherFilePath)
    {
        // Started through the shell, the watcher inherits none of the caller's handles.
        ProcessStartInfo startInfo = new(watcherFilePath) { UseShellExecute = true };

        Process.Start(startInfo)?.Dispose();
    }

    /// <summary>
    /// True when no watcher of the home folder runs any more.
    /// </summary>
    public static bool StopAndWait(BetterSavesPaths paths, TimeSpan timeout)
    {
        if (!WatcherService.IsRunningFor(paths.HomeDirectoryPath))
        {
            return true;
        }

        WatcherCommands.RequestStop(paths.CommandDirectoryPath);
        long waitStartedTimestamp = Stopwatch.GetTimestamp();

        while (WatcherService.IsRunningFor(paths.HomeDirectoryPath))
        {
            if (Stopwatch.GetElapsedTime(waitStartedTimestamp) >= timeout)
            {
                return false;
            }

            Thread.Sleep(POLL_INTERVAL);
        }

        return true;
    }
}
