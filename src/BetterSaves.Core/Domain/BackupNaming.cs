using System.Globalization;

namespace BetterSaves.Domain;

/// <summary>
/// Names such as <c>2026-12-02_05-45-10_scheduled_full.zip</c>, so listing backups opens no archive.
/// </summary>
public static class BackupNaming
{
    public const string BACKUP_FILE_EXTENSION = ".zip";

    /// <summary>
    /// Marks a backup still being written, or never finished.
    /// </summary>
    public const string PARTIAL_FILE_SUFFIX = ".partial";

    private const string TIMESTAMP_FORMAT = "yyyy-MM-dd_HH-mm-ss";
    private const char PART_SEPARATOR = '_';
    private const int TIMESTAMP_SEPARATOR_COUNT = 1;
    private const int MINIMUM_PART_COUNT = 4;

    public static string ToToken(BackupKind kind) => kind switch
    {
        BackupKind.Scheduled => "scheduled",
        BackupKind.GameSave => "gamesave",
        BackupKind.SessionEnd => "sessionend",
        BackupKind.Manual => "manual",
        BackupKind.PreRestore => "prerestore",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Not expected: {kind}")
    };

    public static string ToToken(SaveCompleteness completeness) => completeness switch
    {
        SaveCompleteness.FullSave => "full",
        SaveCompleteness.Live => "live",
        SaveCompleteness.HotSave => "hot",
        SaveCompleteness.Closed => "closed",
        _ => throw new ArgumentOutOfRangeException(nameof(completeness), $"Not expected: {completeness}")
    };

    /// <summary>
    /// The sequence number counts the backups made in the same second, from 1.
    /// </summary>
    public static string BuildFileName(DateTime createdLocal, BackupKind kind, SaveCompleteness completeness, int sequenceNumber = 1)
    {
        string timestamp = createdLocal.ToString(TIMESTAMP_FORMAT, CultureInfo.InvariantCulture);
        string sequencePart = sequenceNumber > 1
            ? string.Create(CultureInfo.InvariantCulture, $"{PART_SEPARATOR}{sequenceNumber}")
            : string.Empty;

        return $"{timestamp}{PART_SEPARATOR}{ToToken(kind)}{PART_SEPARATOR}{ToToken(completeness)}{sequencePart}{BACKUP_FILE_EXTENSION}";
    }

    public static bool TryParseFileName(string fileName, out DateTime createdLocal, out BackupKind kind, out SaveCompleteness completeness)
    {
        createdLocal = default;
        kind = default;
        completeness = default;

        ReadOnlySpan<char> name = Path.GetFileName(fileName.AsSpan());

        if (!name.EndsWith(BACKUP_FILE_EXTENSION, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        name = name[..^BACKUP_FILE_EXTENSION.Length];

        // The timestamp holds one separator too, so the parts are date, time, kind, completeness and an optional sequence number.
        Span<Range> partRanges = stackalloc Range[MINIMUM_PART_COUNT + TIMESTAMP_SEPARATOR_COUNT + 1];
        int partCount = name.Split(partRanges, PART_SEPARATOR);

        if (partCount < MINIMUM_PART_COUNT || partCount > MINIMUM_PART_COUNT + 1)
        {
            return false;
        }

        ReadOnlySpan<char> timestamp = name[..partRanges[1].End];

        return DateTime.TryParseExact(timestamp, TIMESTAMP_FORMAT, CultureInfo.InvariantCulture, DateTimeStyles.None, out createdLocal)
            && TryParseKind(name[partRanges[2]], out kind)
            && TryParseCompleteness(name[partRanges[3]], out completeness)
            && (partCount == MINIMUM_PART_COUNT || int.TryParse(name[partRanges[4]], NumberStyles.None, CultureInfo.InvariantCulture, out _));
    }

    private static bool TryParseKind(ReadOnlySpan<char> token, out BackupKind kind)
    {
        foreach (BackupKind candidate in Enum.GetValues<BackupKind>())
        {
            if (token.Equals(ToToken(candidate), StringComparison.OrdinalIgnoreCase))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }

    private static bool TryParseCompleteness(ReadOnlySpan<char> token, out SaveCompleteness completeness)
    {
        foreach (SaveCompleteness candidate in Enum.GetValues<SaveCompleteness>())
        {
            if (token.Equals(ToToken(candidate), StringComparison.OrdinalIgnoreCase))
            {
                completeness = candidate;
                return true;
            }
        }

        completeness = default;
        return false;
    }
}
