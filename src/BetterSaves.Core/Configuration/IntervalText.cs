using System.Globalization;

namespace BetterSaves.Configuration;

/// <summary>
/// Writes an interval the same way the mod does in the game.
/// </summary>
public static class IntervalText
{
    private const long SECONDS_PER_MINUTE = 60;

    public static string Describe(TimeSpan interval)
    {
        long totalSeconds = Math.Max(0, (long)Math.Round(interval.TotalSeconds));
        long minutes = totalSeconds / SECONDS_PER_MINUTE;
        long seconds = totalSeconds % SECONDS_PER_MINUTE;

        if (minutes == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{seconds} s");
        }

        return seconds == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes} min")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes} min {seconds} s");
    }
}
