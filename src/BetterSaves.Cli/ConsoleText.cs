using System.Globalization;
using BetterSaves.Domain;

namespace BetterSaves.Cli;

internal static class ConsoleText
{
    private const double BYTES_IN_MEGABYTE = 1024d * 1024d;
    private const string LOCAL_TIME_FORMAT = "yyyy-MM-dd HH:mm:ss";
    private const int HOURS_IN_DAY = 24;
    private const int MINUTES_IN_HOUR = 60;
    private const string YES_ANSWER = "y";
    private const string YES_WORD_ANSWER = "yes";

    public static string FormatSize(long sizeBytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{sizeBytes / BYTES_IN_MEGABYTE:0.0} MB");

    public static string FormatLocalTime(DateTime localTime) =>
        localTime.ToString(LOCAL_TIME_FORMAT, CultureInfo.InvariantCulture);

    public static string FormatAge(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        if (age.TotalMinutes < 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{age.Seconds} s ago");
        }

        if (age.TotalHours < 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{age.Minutes} min ago");
        }

        return age.TotalDays < 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours} h {age.Minutes % MINUTES_IN_HOUR} min ago")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalDays} d {age.Hours % HOURS_IN_DAY} h ago");
    }

    public static string DescribeKind(BackupKind kind) => kind switch
    {
        BackupKind.Scheduled => "scheduled",
        BackupKind.GameSave => "after game save",
        BackupKind.SessionEnd => "session end",
        BackupKind.Manual => "manual",
        BackupKind.PreRestore => "before a restore",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Not expected: {kind}")
    };

    public static string DescribeCompleteness(SaveCompleteness completeness) => completeness switch
    {
        SaveCompleteness.FullSave => "full save",
        SaveCompleteness.Live => "live save",
        SaveCompleteness.HotSave => "hot save only",
        SaveCompleteness.Closed => "game not in save",
        _ => throw new ArgumentOutOfRangeException(nameof(completeness), $"Not expected: {completeness}")
    };

    /// <summary>
    /// The newest comes last, so that it stays in view above a question.
    /// </summary>
    public static void PrintBackups(IReadOnlyList<BackupDescriptor> backupsNewestFirst)
    {
        DateTime localNow = DateTime.Now;

        for (int backupIndex = backupsNewestFirst.Count - 1; backupIndex >= 0; backupIndex--)
        {
            BackupDescriptor backup = backupsNewestFirst[backupIndex];

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {backupIndex + 1,3}  {FormatLocalTime(backup.CreatedLocal)}  {FormatAge(localNow - backup.CreatedLocal),-16} {DescribeKind(backup.Kind),-16} {DescribeCompleteness(backup.Completeness),-17} {FormatSize(backup.SizeBytes),9}"));
        }
    }

    public static bool Confirm(string question)
    {
        Console.Write($"{question} [y/N] ");
        string? answer = Console.ReadLine()?.Trim();

        return string.Equals(answer, YES_ANSWER, StringComparison.OrdinalIgnoreCase)
            || string.Equals(answer, YES_WORD_ANSWER, StringComparison.OrdinalIgnoreCase);
    }
}
