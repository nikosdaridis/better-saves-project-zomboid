using System.Globalization;
using System.Security.Cryptography;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Storage;

namespace BetterSaves.GameIntegration;

public enum SaveReply
{
    /// <summary>
    /// The mod has not answered a request yet.
    /// </summary>
    None,

    /// <summary>
    /// The game wrote a full save.
    /// </summary>
    SavedFull,

    /// <summary>
    /// The mod saved the game in parts as it ran, and the game's background save follows within a second.
    /// </summary>
    SavedLive,

    /// <summary>
    /// The mod did not save because the character is dead.
    /// </summary>
    SkippedDead,

    /// <summary>
    /// The mod did not save for another reason, such as no character being loaded.
    /// </summary>
    SkippedOther,

    /// <summary>
    /// The game's save call failed.
    /// </summary>
    Failed
}

public sealed record ModReport
{
    public required string ModVersion { get; init; }

    public required long ReportUnixMilliseconds { get; init; }

    public required string SessionId { get; init; }

    public required SaveIdentity Identity { get; init; }

    public required PlayerState PlayerState { get; init; }

    public required long LastRequestId { get; init; }

    public required SaveReply LastRequestReply { get; init; }

    public required string LastRequestResultText { get; init; }

    public required long LastFullSaveUnixMilliseconds { get; init; }

    public required bool WasLastFullSaveRequested { get; init; }

    public required bool IsFullSaveWelcome { get; init; }

    public required bool IsGamePaused { get; init; }

    public LiveSaveCost? LastLiveSave { get; init; }

    public required GameSnapshotInfo Game { get; init; }

    internal static bool TryCreate(Dictionary<string, string> valueMap, out ModReport? report)
    {
        report = null;

        if (ModProtocol.ReadLong(valueMap, ModProtocol.PROTOCOL_KEY) != ModProtocol.PROTOCOL_VERSION
            || !SaveIdentity.TryCreate(ModProtocol.ReadText(valueMap, ModProtocol.GAME_MODE_KEY), ModProtocol.ReadText(valueMap, ModProtocol.SAVE_NAME_KEY), out SaveIdentity identity))
        {
            return false;
        }

        string resultText = ModProtocol.ReadText(valueMap, ModProtocol.LAST_REQUEST_RESULT_KEY);
        long fullSaveDurationMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_FULL_SAVE_DURATION_KEY);
        PlayerState playerState = ModProtocol.ReadPlayerState(valueMap);

        report = new ModReport
        {
            ModVersion = ModProtocol.ReadText(valueMap, ModProtocol.MOD_VERSION_KEY),
            ReportUnixMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.REPORT_TIME_KEY),
            SessionId = ModProtocol.ReadText(valueMap, ModProtocol.SESSION_ID_KEY),
            Identity = identity,
            PlayerState = playerState,
            LastRequestId = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_REQUEST_ID_KEY),
            LastRequestReply = ToReply(resultText),
            LastRequestResultText = resultText,
            LastFullSaveUnixMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_FULL_SAVE_TIME_KEY),
            WasLastFullSaveRequested = ModProtocol.ReadText(valueMap, ModProtocol.LAST_FULL_SAVE_REQUESTED_KEY) == ModProtocol.TRUE_VALUE,
            IsFullSaveWelcome = ModProtocol.ReadText(valueMap, ModProtocol.FULL_SAVE_WELCOME_KEY) == ModProtocol.TRUE_VALUE,
            IsGamePaused = ModProtocol.ReadText(valueMap, ModProtocol.GAME_PAUSED_KEY) == ModProtocol.TRUE_VALUE,
            LastLiveSave = LiveSaveCost.TryRead(valueMap),
            Game = new GameSnapshotInfo
            {
                GameVersion = NullIfEmpty(ModProtocol.ReadText(valueMap, ModProtocol.GAME_VERSION_KEY)),
                GameDateText = NullIfEmpty(ModProtocol.ReadText(valueMap, ModProtocol.GAME_DATE_KEY)),
                CharacterName = NullIfEmpty(ModProtocol.ReadText(valueMap, ModProtocol.CHARACTER_NAME_KEY)),
                HoursSurvived = double.TryParse(ModProtocol.ReadText(valueMap, ModProtocol.HOURS_SURVIVED_KEY), NumberStyles.Float, CultureInfo.InvariantCulture, out double hoursSurvived)
                    ? hoursSurvived
                    : null,
                FullSaveDurationMilliseconds = fullSaveDurationMilliseconds > 0 ? fullSaveDurationMilliseconds : null,
                PlayerState = playerState == PlayerState.Unknown ? null : playerState,
                Infection = ModProtocol.ReadInfection(valueMap)
            }
        };

        return true;
    }

    private static SaveReply ToReply(string resultText) => resultText switch
    {
        { Length: 0 } => SaveReply.None,
        ModProtocol.SAVED_RESULT => SaveReply.SavedFull,
        ModProtocol.SAVED_LIVE_RESULT => SaveReply.SavedLive,
        ModProtocol.SKIPPED_DEAD_RESULT => SaveReply.SkippedDead,
        _ when resultText.StartsWith(ModProtocol.SKIPPED_RESULT_PREFIX, StringComparison.Ordinal) => SaveReply.SkippedOther,
        _ => SaveReply.Failed
    };

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;
}

public sealed record LiveSaveCost
{
    private const char PART_SEPARATOR = ',';

    public required long RequestId { get; init; }

    /// <summary>
    /// When the mod asked for the game's background save, the live save's last part.
    /// </summary>
    public required long FinishedUnixMilliseconds { get; init; }

    public required long DurationMilliseconds { get; init; }

    public required int PartCount { get; init; }

    public required string LongestPartName { get; init; }

    public required long LongestPartMilliseconds { get; init; }

    public required IReadOnlyList<string> FailedPartNames { get; init; }

    public required long LongestFrameBeforeMilliseconds { get; init; }

    public required long LongestFrameDuringMilliseconds { get; init; }

    public bool HasFrames => LongestFrameDuringMilliseconds > 0;

    internal static LiveSaveCost? TryRead(Dictionary<string, string> valueMap)
    {
        long requestId = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_REQUEST_ID_KEY);

        if (requestId <= 0)
        {
            return null;
        }

        string failedPartsText = ModProtocol.ReadText(valueMap, ModProtocol.LAST_LIVE_SAVE_FAILED_PARTS_KEY);

        return new LiveSaveCost
        {
            RequestId = requestId,
            FinishedUnixMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_TIME_KEY),
            DurationMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_DURATION_KEY),
            PartCount = (int)Math.Clamp(ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_PART_COUNT_KEY), 0, int.MaxValue),
            LongestPartName = ModProtocol.ReadText(valueMap, ModProtocol.LAST_LIVE_SAVE_LONGEST_PART_KEY),
            LongestPartMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_LONGEST_PART_DURATION_KEY),
            FailedPartNames = failedPartsText.Length == 0 ? [] : failedPartsText.Split(PART_SEPARATOR, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            LongestFrameBeforeMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_FRAME_BEFORE_KEY),
            LongestFrameDuringMilliseconds = ModProtocol.ReadLong(valueMap, ModProtocol.LAST_LIVE_SAVE_FRAME_DURING_KEY)
        };
    }
}

public sealed record WatcherAnnouncement
{
    public required long HeartbeatUnixMilliseconds { get; init; }

    /// <summary>
    /// Set in the last announcement of a watcher that ends, so the game need not wait for the heartbeat to grow old.
    /// </summary>
    public bool IsStopped { get; init; }

    public required BetterSavesOptions Settings { get; init; }

    /// <summary>
    /// Null when only Windows knows, and the mod then leaves its tick box alone.
    /// </summary>
    public bool? StartsWithWindows { get; init; }

    public long RequestId { get; init; }

    public long RequestUnixMilliseconds { get; init; }

    /// <summary>
    /// The mod shows a notice only when this id is new.
    /// </summary>
    public long NoticeId { get; init; }

    public ModNoticeKind NoticeKind { get; init; } = ModNoticeKind.Info;

    public string NoticeText { get; init; } = string.Empty;

    public string WatcherVersion { get; init; } = string.Empty;

    /// <summary>
    /// The mod reads the list again only when this number changes.
    /// </summary>
    public long BackupListRevision { get; init; }

    public long CommandId { get; init; }

    public ModCommandState CommandState { get; init; }

    public string CommandText { get; init; } = string.Empty;

    /// <summary>
    /// The last moment a waiting restore still goes ahead, or zero when none waits.
    /// </summary>
    public long CommandDeadlineUnixMilliseconds { get; init; }

    public int? CommandProgressPercent { get; init; }

    public HelperUpdateState UpdateState { get; init; }

    public bool IsBusy { get; init; }

    internal List<KeyValuePair<string, string>> ToPairs()
    {
        List<KeyValuePair<string, string>> pairs =
        [
            new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION)),
            new(ModProtocol.WATCHER_VERSION_KEY, WatcherVersion),
            new(ModProtocol.HEARTBEAT_KEY, ModProtocol.ToText(HeartbeatUnixMilliseconds)),
            new(ModProtocol.STOPPED_KEY, ModProtocol.ToText(IsStopped)),
            new(ModProtocol.BUSY_KEY, ModProtocol.ToText(IsBusy)),
            new(ModProtocol.SETTINGS_REVISION_KEY, ModProtocol.ToText(Settings.ModSettingsRevision))
        ];

        InGameSettings.AppendTo(pairs, Settings);

        if (StartsWithWindows is bool startsWithWindows)
        {
            pairs.Add(new(ModProtocol.START_WITH_WINDOWS_KEY, ModProtocol.ToText(startsWithWindows)));
        }

        pairs.Add(new(ModProtocol.REQUEST_ID_KEY, ModProtocol.ToText(RequestId)));
        pairs.Add(new(ModProtocol.REQUEST_TIME_KEY, ModProtocol.ToText(RequestUnixMilliseconds)));
        pairs.Add(new(ModProtocol.NOTICE_ID_KEY, ModProtocol.ToText(NoticeId)));
        pairs.Add(new(ModProtocol.NOTICE_KIND_KEY, NoticeKind switch
        {
            ModNoticeKind.Info => ModProtocol.INFO_NOTICE_KIND,
            ModNoticeKind.Warning => ModProtocol.WARNING_NOTICE_KIND,
            ModNoticeKind.Backup => ModProtocol.BACKUP_NOTICE_KIND,
            _ => throw new ArgumentOutOfRangeException(nameof(NoticeKind), $"Not expected: {NoticeKind}")
        }));
        pairs.Add(new(ModProtocol.NOTICE_TEXT_KEY, NoticeText));
        pairs.Add(new(ModProtocol.BACKUPS_REVISION_KEY, ModProtocol.ToText(BackupListRevision)));
        pairs.Add(new(ModProtocol.COMMAND_ID_KEY, ModProtocol.ToText(CommandId)));
        pairs.Add(new(ModProtocol.COMMAND_STATE_KEY, ModCommandStates.ToText(CommandState)));
        pairs.Add(new(ModProtocol.COMMAND_TEXT_KEY, CommandText));
        pairs.Add(new(ModProtocol.COMMAND_DEADLINE_KEY, ModProtocol.ToText(CommandDeadlineUnixMilliseconds)));
        pairs.Add(new(ModProtocol.COMMAND_PROGRESS_KEY, CommandProgressPercent is int percent ? ModProtocol.ToText(percent) : string.Empty));
        pairs.Add(new(ModProtocol.UPDATE_STATE_KEY, UpdateState switch
        {
            HelperUpdateState.None => string.Empty,
            HelperUpdateState.Fetching => ModProtocol.FETCHING_UPDATE_STATE,
            HelperUpdateState.Waiting => ModProtocol.WAITING_UPDATE_STATE,
            HelperUpdateState.Installing => ModProtocol.INSTALLING_UPDATE_STATE,
            HelperUpdateState.Unreachable => ModProtocol.UNREACHABLE_UPDATE_STATE,
            HelperUpdateState.WrongFile => ModProtocol.WRONG_FILE_UPDATE_STATE,
            HelperUpdateState.NotInstalled => ModProtocol.NOT_INSTALLED_UPDATE_STATE,
            _ => throw new ArgumentOutOfRangeException(nameof(UpdateState), $"Not expected: {UpdateState}")
        }));

        return pairs;
    }
}

public enum ModNoticeKind
{
    /// <summary>
    /// A routine line, which the mod shows only to a player who wants those.
    /// </summary>
    Info,

    /// <summary>
    /// Something that can cost progress, which the mod always shows.
    /// </summary>
    Warning,

    /// <summary>
    /// A backup was made, and the mod ends its Spiffo with it.
    /// </summary>
    Backup
}

public enum HelperUpdateState
{
    /// <summary>
    /// No newer helper is known.
    /// </summary>
    None,

    /// <summary>
    /// The installer of a newer helper is on its way.
    /// </summary>
    Fetching,

    /// <summary>
    /// The installer is here and starts once no save is loaded and nothing is under way.
    /// </summary>
    Waiting,

    /// <summary>
    /// Windows Installer runs, and ends this helper as one of its first steps.
    /// </summary>
    Installing,

    /// <summary>
    /// The installer could not be fetched.
    /// </summary>
    Unreachable,

    /// <summary>
    /// The fetched file was not the one that the mod names, so it was thrown away.
    /// </summary>
    WrongFile,

    /// <summary>
    /// Windows Installer did not put the newer helper in place.
    /// </summary>
    NotInstalled
}

public enum ModCommandKind
{
    BackupNow,

    Restore,

    OpenFolder,

    DeleteBackups
}

public enum ModCommandState
{
    /// <summary>
    /// No command was taken yet.
    /// </summary>
    None,

    /// <summary>
    /// The watcher is making the backup, or checking and unpacking the one to restore.
    /// </summary>
    Working,

    /// <summary>
    /// A restore only, unpacked and waiting for the game to let go of the save.
    /// </summary>
    Ready,

    /// <summary>
    /// The command was carried out.
    /// </summary>
    Done,

    /// <summary>
    /// The command was not carried out, and nothing was changed.
    /// </summary>
    Failed
}

internal static class ModCommandStates
{
    public static string ToText(ModCommandState state) => state switch
    {
        ModCommandState.None => string.Empty,
        ModCommandState.Working => ModProtocol.WORKING_COMMAND_STATE,
        ModCommandState.Ready => ModProtocol.READY_COMMAND_STATE,
        ModCommandState.Done => ModProtocol.DONE_COMMAND_STATE,
        ModCommandState.Failed => ModProtocol.FAILED_COMMAND_STATE,
        _ => throw new ArgumentOutOfRangeException(nameof(state), $"Not expected: {state}")
    };

    public static ModCommandState Parse(string text) => text switch
    {
        ModProtocol.WORKING_COMMAND_STATE => ModCommandState.Working,
        ModProtocol.READY_COMMAND_STATE => ModCommandState.Ready,
        ModProtocol.DONE_COMMAND_STATE => ModCommandState.Done,
        ModProtocol.FAILED_COMMAND_STATE => ModCommandState.Failed,
        _ => ModCommandState.None
    };
}

public sealed record AnnouncedCommand(long CommandId, ModCommandState State, string Text)
{
    internal static AnnouncedCommand? TryCreate(Dictionary<string, string> valueMap)
    {
        long commandId = ModProtocol.ReadLong(valueMap, ModProtocol.COMMAND_ID_KEY);

        return ModProtocol.ReadLong(valueMap, ModProtocol.PROTOCOL_KEY) == ModProtocol.PROTOCOL_VERSION && commandId > 0
            ? new AnnouncedCommand(
                commandId,
                ModCommandStates.Parse(ModProtocol.ReadText(valueMap, ModProtocol.COMMAND_STATE_KEY)),
                ModProtocol.ReadText(valueMap, ModProtocol.COMMAND_TEXT_KEY))
            : null;
    }
}

/// <summary>
/// The helper that was released together with the installed mod.
/// </summary>
public sealed record HelperRelease(Version Version, string InstallerFingerprint)
{
    private const int FINGERPRINT_LENGTH = SHA256.HashSizeInBytes * 2;

    internal static HelperRelease? TryCreate(Dictionary<string, string> valueMap)
    {
        string versionText = ModProtocol.ReadText(valueMap, ModProtocol.HELPER_VERSION_KEY);
        string fingerprint = ModProtocol.ReadText(valueMap, ModProtocol.HELPER_FINGERPRINT_KEY);

        // The version becomes part of an address, so only plain numbers may pass.
        return ModProtocol.ReadLong(valueMap, ModProtocol.PROTOCOL_KEY) == ModProtocol.PROTOCOL_VERSION
            && Version.TryParse(versionText, out Version? version)
            && version is { Build: >= 0, Revision: < 0 }
            && version.ToString() == versionText
            && fingerprint.Length == FINGERPRINT_LENGTH
            && fingerprint.All(char.IsAsciiHexDigit)
                ? new HelperRelease(version, fingerprint)
                : null;
    }
}

/// <summary>
/// The newest lines of the helper's log, both lists with the oldest first.
/// </summary>
public sealed record RecentLines(IReadOnlyList<string> Problems, IReadOnlyList<string> Lines)
{
    internal static RecentLines Create(Dictionary<string, string> valueMap) =>
        new(ReadNumbered(valueMap, ModProtocol.LOG_PROBLEM_KEY), ReadNumbered(valueMap, ModProtocol.LOG_LINE_KEY));

    internal List<KeyValuePair<string, string>> ToPairs() =>
    [
        new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION)),
        .. ToNumbered(Problems, ModProtocol.LOG_PROBLEM_KEY),
        .. ToNumbered(Lines, ModProtocol.LOG_LINE_KEY)
    ];

    private static IEnumerable<KeyValuePair<string, string>> ToNumbered(IReadOnlyList<string> values, string key) =>
        values.Select((value, index) => new KeyValuePair<string, string>(ModProtocol.ToNumberedKey(index + 1, key), value));

    private static List<string> ReadNumbered(Dictionary<string, string> valueMap, string key)
    {
        List<string> values = [];

        while (valueMap.TryGetValue(ModProtocol.ToNumberedKey(values.Count + 1, key), out string? value))
        {
            values.Add(value);
        }

        return values;
    }
}

public sealed record ModCommand
{
    public required long CommandId { get; init; }

    public required ModCommandKind Kind { get; init; }

    public required SaveIdentity Identity { get; init; }

    /// <summary>
    /// Empty for a command that is about no single backup, and for a folder opened with none picked.
    /// </summary>
    public string BackupFileName { get; init; } = string.Empty;

    /// <summary>
    /// A command the mod gave up on before the watcher finished it is withdrawn, and must be neither started nor finished.
    /// </summary>
    public bool IsHandledByMod { get; init; }

    internal static bool TryCreate(Dictionary<string, string> valueMap, out ModCommand? command)
    {
        command = null;
        long commandId = ModProtocol.ReadLong(valueMap, ModProtocol.COMMAND_ID_KEY);

        // The folder of the file is open to every mod, so every value is checked before anything acts on it.
        if (ModProtocol.ReadLong(valueMap, ModProtocol.PROTOCOL_KEY) != ModProtocol.PROTOCOL_VERSION
            || commandId <= 0
            || commandId > ModProtocol.LATEST_TIMESTAMP_NUMBER
            || !SaveIdentity.TryParse(ModProtocol.ReadText(valueMap, ModProtocol.COMMAND_SAVE_KEY), out SaveIdentity identity))
        {
            return false;
        }

        string backupFileName = ModProtocol.ReadText(valueMap, ModProtocol.COMMAND_BACKUP_FILE_KEY);

        ModCommandKind? kind = ModProtocol.ReadText(valueMap, ModProtocol.COMMAND_KEY) switch
        {
            ModProtocol.BACKUP_NOW_COMMAND => ModCommandKind.BackupNow,

            // The backup is named by its file name alone, since a path could point anywhere.
            ModProtocol.RESTORE_COMMAND when IsBackupFileName(backupFileName) => ModCommandKind.Restore,
            ModProtocol.OPEN_FOLDER_COMMAND when backupFileName.Length == 0 || IsBackupFileName(backupFileName) => ModCommandKind.OpenFolder,
            ModProtocol.DELETE_BACKUPS_COMMAND => ModCommandKind.DeleteBackups,
            _ => null
        };

        if (kind is not ModCommandKind commandKind)
        {
            return false;
        }

        command = new ModCommand
        {
            CommandId = commandId,
            Kind = commandKind,
            Identity = identity,
            BackupFileName = commandKind is ModCommandKind.BackupNow or ModCommandKind.DeleteBackups ? string.Empty : backupFileName,
            IsHandledByMod = ModProtocol.ReadOptionalFlag(valueMap, ModProtocol.COMMAND_HANDLED_KEY) == true
        };

        return true;
    }

    private static bool IsBackupFileName(string text) =>
        text.AsSpan().SequenceEqual(Path.GetFileName(text.AsSpan())) && BackupNaming.TryParseFileName(text, out _, out _, out _);
}

internal static class BackupListMessage
{
    public const int MAXIMUM_BACKUPS_PER_SAVE = 250;

    private const string TIME_TEXT_FORMAT = "yyyy-MM-dd HH:mm";

    public static List<KeyValuePair<string, string>> ToEntryPairs(IReadOnlyList<BackupListing> listings, TimeZoneInfo localTimeZone)
    {
        List<KeyValuePair<string, string>> pairs = [default];
        int entryNumber = 0;

        foreach (BackupListing listing in SelectListed(listings))
        {
            BackupDescriptor backup = listing.Backup;
            entryNumber++;

            string timeText = TimeZoneInfo.ConvertTime(listing.CreatedUtc, localTimeZone).ToString(TIME_TEXT_FORMAT, CultureInfo.InvariantCulture);

            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_SAVE_KEY), backup.Identity.ToString()));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_FILE_KEY), backup.FileName));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_TIME_KEY), ModProtocol.ToText(listing.CreatedUtc.ToUnixTimeMilliseconds())));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_TIME_TEXT_KEY), timeText));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_WHY_KEY), BackupNaming.ToToken(backup.Kind)));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_COMPLETENESS_KEY), BackupNaming.ToToken(backup.Completeness)));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_SIZE_KEY), ModProtocol.ToText(backup.SizeBytes)));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.GAME_DATE_KEY), listing.Game?.GameDateText ?? string.Empty));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.CHARACTER_NAME_KEY), listing.Game?.CharacterName ?? string.Empty));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.PLAYER_STATE_KEY), ModProtocol.ToText(listing.Game?.PlayerState)));

            if (listing.Game?.Infection is CharacterInfection infection)
            {
                pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.INFECTION_KEY), ModProtocol.ToText(infection)));
            }

            // A picture is named only once it is in place, since the game remembers a missing one for the rest of the session.
            (string pictureFileName, long pictureUnixMilliseconds) = listing is { PictureFileName: string fileName, Picture: SavePicture picture }
                ? (fileName, picture.WrittenUtc.ToUnixTimeMilliseconds())
                : (string.Empty, 0);

            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_PICTURE_KEY), pictureFileName));
            pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_PICTURE_TIME_KEY), ModProtocol.ToText(pictureUnixMilliseconds)));

            if (listing.Absence is SaveAbsence absence)
            {
                pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.SAVE_STATE_KEY), absence.WasDeletedInGame ? ModProtocol.DELETED_SAVE_STATE : ModProtocol.GONE_SAVE_STATE));
                pairs.Add(new(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUPS_DELETION_TIME_KEY), ModProtocol.ToText(absence.BackupsDeletedUtc?.ToUnixTimeMilliseconds() ?? 0)));
            }
        }

        pairs[0] = new(ModProtocol.BACKUP_COUNT_KEY, ModProtocol.ToText(entryNumber));
        return pairs;
    }

    /// <summary>
    /// The listings must come save after save, each save's newest first.
    /// </summary>
    public static IEnumerable<BackupListing> SelectListed(IReadOnlyList<BackupListing> listings)
    {
        SaveIdentity? currentSave = null;
        int listedOfCurrentSaveCount = 0;

        foreach (BackupListing listing in listings)
        {
            if (currentSave != listing.Backup.Identity)
            {
                currentSave = listing.Backup.Identity;
                listedOfCurrentSaveCount = 0;
            }

            if (listedOfCurrentSaveCount < MAXIMUM_BACKUPS_PER_SAVE)
            {
                listedOfCurrentSaveCount++;
                yield return listing;
            }
        }
    }
}

/// <summary>
/// The mod adds a save as the player deletes it, and the watcher empties the file.
/// </summary>
internal static class DeletedSavesMessage
{
    public static readonly KeyValuePair<string, string>[] EMPTY = [new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION))];

    public static List<SaveIdentity> Read(Dictionary<string, string> valueMap)
    {
        List<SaveIdentity> deletedSaves = [];

        if (ModProtocol.ReadLong(valueMap, ModProtocol.PROTOCOL_KEY) != ModProtocol.PROTOCOL_VERSION)
        {
            return deletedSaves;
        }

        for (int entryNumber = 1; valueMap.TryGetValue(ModProtocol.ToNumberedKey(entryNumber, ModProtocol.BACKUP_SAVE_KEY), out string? saveText); entryNumber++)
        {
            // The folder of the file is open to every mod.
            if (SaveIdentity.TryParse(saveText, out SaveIdentity identity))
            {
                deletedSaves.Add(identity);
            }
        }

        return deletedSaves;
    }
}

public sealed record ModSettingsChange
{
    private readonly Dictionary<string, string> _valueMap;

    private ModSettingsChange(long revision, Dictionary<string, string> valueMap)
    {
        Revision = revision;
        _valueMap = valueMap;
    }

    public long Revision { get; }

    public bool HasSettings => InGameSettings.HasAny(_valueMap) || StartsWithWindows is not null;

    /// <summary>
    /// Null when the change says nothing about it.
    /// </summary>
    public bool? StartsWithWindows => ModProtocol.ReadOptionalFlag(_valueMap, ModProtocol.START_WITH_WINDOWS_KEY);

    public BetterSavesOptions ApplyTo(BetterSavesOptions options) =>
        (InGameSettings.Take(options, _valueMap) with { ModSettingsRevision = Revision }).Normalize();

    internal static bool TryCreate(Dictionary<string, string> valueMap, out ModSettingsChange? change)
    {
        long revision = ModProtocol.ReadLong(valueMap, ModProtocol.SETTINGS_REVISION_KEY);

        // The folder of the file is open to every mod, so nothing in it may be able to stop the watcher.
        bool isChange = ModProtocol.ReadLong(valueMap, ModProtocol.PROTOCOL_KEY) == ModProtocol.PROTOCOL_VERSION
            && revision > 0
            && revision <= ModProtocol.LATEST_TIMESTAMP_NUMBER;

        change = isChange ? new ModSettingsChange(revision, valueMap) : null;
        return isChange;
    }
}
