using System.ComponentModel;
using System.Diagnostics;

namespace BetterSaves.GameIntegration;

/// <summary>
/// The start time is <see cref="DateTimeOffset.MinValue"/> when the system would not tell it.
/// </summary>
public sealed record GameProcessInfo(int ProcessId, DateTimeOffset StartedUtc);

public static class GameProcessProbe
{
    /// <summary>
    /// Returns the process that started first when more than one runs.
    /// </summary>
    public static GameProcessInfo? Find(string processName)
    {
        GameProcessInfo? earliestProcess = null;

        foreach (Process process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                DateTimeOffset startedUtc = ReadStartTimeUtc(process);

                if (earliestProcess is null || startedUtc < earliestProcess.StartedUtc)
                {
                    earliestProcess = new GameProcessInfo(process.Id, startedUtc);
                }
            }
        }

        return earliestProcess;
    }

    private static DateTimeOffset ReadStartTimeUtc(Process process)
    {
        try
        {
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // The process ended in this instant, or it belongs to another account.
            return DateTimeOffset.MinValue;
        }
    }
}
