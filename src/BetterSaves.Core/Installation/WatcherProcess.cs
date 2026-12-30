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

    public static SwitchResult StopAndWait(BetterSavesPaths paths, TimeSpan timeout)
    {
        if (!WatcherService.IsRunningFor(paths.HomeDirectoryPath))
        {
            return SwitchResult.AlreadySo;
        }

        WatcherCommands.RequestStop(paths.CommandDirectoryPath);
        return WaitUntilEnded(paths.HomeDirectoryPath, timeout) ? SwitchResult.Done : SwitchResult.Failed;
    }

    public static bool WaitUntilRunning(string homeDirectoryPath, TimeSpan timeout) =>
        WaitUntil(isRunning: true, homeDirectoryPath, timeout);

    public static bool WaitUntilEnded(string homeDirectoryPath, TimeSpan timeout) =>
        WaitUntil(isRunning: false, homeDirectoryPath, timeout);

    private static bool WaitUntil(bool isRunning, string homeDirectoryPath, TimeSpan timeout)
    {
        long waitStartedTimestamp = Stopwatch.GetTimestamp();

        while (WatcherService.IsRunningFor(homeDirectoryPath) != isRunning)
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
