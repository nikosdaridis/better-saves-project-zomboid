using System.Globalization;
using System.Text;
using BetterSaves.Domain;

namespace BetterSaves.GameIntegration;

/// <summary>
/// Every key here is also in the mod's own scripts.
/// </summary>
internal static class ModProtocol
{
    public const int PROTOCOL_VERSION = 1;
    public const string WATCHER_FILE_NAME = "watcher.txt";
    public const string MOD_FILE_NAME = "mod.txt";
    public const string SETTINGS_FILE_NAME = "settings.txt";
    public const string BACKUPS_FILE_NAME = "backups.txt";
    public const string COMMAND_FILE_NAME = "command.txt";
    public const string RELEASE_FILE_NAME = "release.txt";
    public const string LOG_FILE_NAME = "log.txt";
    public const string DELETED_SAVES_FILE_NAME = "deleted.txt";

    public static readonly long LATEST_TIMESTAMP_NUMBER = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    public const string PROTOCOL_KEY = "protocol";
    public const string TERMINATOR_KEY = "end";
    public const string TERMINATOR_VALUE = "1";
    public const string TRUE_VALUE = "1";
    public const string FALSE_VALUE = "0";

    public const string SETTINGS_REVISION_KEY = "settingsRevision";
    public const string BACKUP_INTERVAL_KEY = "backupIntervalSeconds";
    public const string MAX_BACKUP_COUNT_KEY = "maxBackupCount";
    public const string DAILY_BACKUP_COUNT_KEY = "dailyBackupCount";
    public const string SAVE_GAME_BEFORE_BACKUP_KEY = "saveGameBeforeBackup";
    public const string SHOW_NOTICES_KEY = "showNotices";
    public const string DELETE_BACKUPS_OF_DELETED_GAMES_KEY = "deleteBackupsOfDeletedGames";
    public const string UPDATE_AUTOMATICALLY_KEY = "updateAutomatically";
    public const string START_WITH_WINDOWS_KEY = "startWithWindows";

    public const string HEARTBEAT_KEY = "heartbeatUnixMs";
    public const string STOPPED_KEY = "stopped";
    public const string REQUEST_ID_KEY = "requestId";
    public const string REQUEST_TIME_KEY = "requestUnixMs";
    public const string NOTICE_ID_KEY = "noticeId";
    public const string NOTICE_KIND_KEY = "noticeKind";
    public const string NOTICE_TEXT_KEY = "noticeText";
    public const string INFO_NOTICE_KIND = "info";
    public const string WARNING_NOTICE_KIND = "warn";
    public const string BACKUP_NOTICE_KIND = "backup";
    public const string WATCHER_VERSION_KEY = "watcherVersion";
    public const string BACKUPS_REVISION_KEY = "backupsRevision";
    public const string COMMAND_STATE_KEY = "commandState";
    public const string COMMAND_TEXT_KEY = "commandText";
    public const string COMMAND_DEADLINE_KEY = "commandDeadlineUnixMs";
    public const string COMMAND_PROGRESS_KEY = "commandProgress";
    public const string BUSY_KEY = "busy";
    public const string WORKING_COMMAND_STATE = "working";
    public const string READY_COMMAND_STATE = "ready";
    public const string DONE_COMMAND_STATE = "done";
    public const string FAILED_COMMAND_STATE = "failed";
    public const string UPDATE_STATE_KEY = "updateState";
    public const string FETCHING_UPDATE_STATE = "fetching";
    public const string WAITING_UPDATE_STATE = "waiting";
    public const string INSTALLING_UPDATE_STATE = "installing";
    public const string UNREACHABLE_UPDATE_STATE = "unreachable";
    public const string WRONG_FILE_UPDATE_STATE = "wrong-file";
    public const string NOT_INSTALLED_UPDATE_STATE = "not-installed";

    public const string REVISION_KEY = "revision";
    public const string BACKUP_COUNT_KEY = "count";
    public const string BACKUP_SAVE_KEY = "save";
    public const string BACKUP_FILE_KEY = "file";
    public const string BACKUP_TIME_KEY = "unixMs";
    public const string BACKUP_TIME_TEXT_KEY = "timeText";
    public const string BACKUP_WHY_KEY = "why";
    public const string BACKUP_COMPLETENESS_KEY = "completeness";
    public const string BACKUP_SIZE_KEY = "sizeBytes";
    public const string BACKUP_PICTURE_KEY = "picture";
    public const string BACKUP_PICTURE_TIME_KEY = "pictureUnixMs";
    public const string SAVE_STATE_KEY = "saveState";
    public const string BACKUPS_DELETION_TIME_KEY = "backupsDeletedUnixMs";
    public const string DELETED_SAVE_STATE = "deleted";
    public const string GONE_SAVE_STATE = "gone";

    public const string COMMAND_ID_KEY = "commandId";
    public const string COMMAND_KEY = "command";
    public const string COMMAND_SAVE_KEY = "save";
    public const string COMMAND_BACKUP_FILE_KEY = "backupFile";

    public const string COMMAND_HANDLED_KEY = "handled";
    public const string BACKUP_NOW_COMMAND = "backup-now";
    public const string RESTORE_COMMAND = "restore";
    public const string OPEN_FOLDER_COMMAND = "open-folder";
    public const string DELETE_BACKUPS_COMMAND = "delete-backups";

    public const string HELPER_VERSION_KEY = "helperVersion";
    public const string HELPER_FINGERPRINT_KEY = "helperSha256";

    public const string LOG_PROBLEM_KEY = "problem";
    public const string LOG_LINE_KEY = "line";

    public const string MOD_VERSION_KEY = "modVersion";
    public const string REPORT_TIME_KEY = "reportUnixMs";
    public const string SESSION_ID_KEY = "sessionId";
    public const string GAME_MODE_KEY = "gameMode";
    public const string SAVE_NAME_KEY = "saveName";
    public const string PLAYER_STATE_KEY = "playerState";
    public const string INFECTION_KEY = "infection";
    public const string GAME_VERSION_KEY = "gameVersion";
    public const string GAME_DATE_KEY = "gameDateText";
    public const string CHARACTER_NAME_KEY = "characterName";
    public const string HOURS_SURVIVED_KEY = "hoursSurvived";
    public const string LAST_REQUEST_ID_KEY = "lastRequestId";
    public const string LAST_REQUEST_RESULT_KEY = "lastRequestResult";
    public const string LAST_FULL_SAVE_TIME_KEY = "lastFullSaveUnixMs";
    public const string LAST_FULL_SAVE_REQUESTED_KEY = "lastFullSaveRequested";
    public const string LAST_FULL_SAVE_DURATION_KEY = "lastFullSaveDurationMs";

    public const string FULL_SAVE_WELCOME_KEY = "fullSaveWelcome";
    public const string GAME_PAUSED_KEY = "gamePaused";

    public const string LAST_LIVE_SAVE_REQUEST_ID_KEY = "lastLiveSaveRequestId";
    public const string LAST_LIVE_SAVE_TIME_KEY = "lastLiveSaveUnixMs";
    public const string LAST_LIVE_SAVE_DURATION_KEY = "lastLiveSaveDurationMs";
    public const string LAST_LIVE_SAVE_PART_COUNT_KEY = "lastLiveSavePartCount";
    public const string LAST_LIVE_SAVE_LONGEST_PART_KEY = "lastLiveSaveLongestPart";
    public const string LAST_LIVE_SAVE_LONGEST_PART_DURATION_KEY = "lastLiveSaveLongestPartMs";
    public const string LAST_LIVE_SAVE_FAILED_PARTS_KEY = "lastLiveSaveFailedParts";
    public const string LAST_LIVE_SAVE_FRAME_BEFORE_KEY = "lastLiveSaveFrameBeforeMs";
    public const string LAST_LIVE_SAVE_FRAME_DURING_KEY = "lastLiveSaveFrameDuringMs";

    public const string ALIVE_PLAYER_STATE = "alive";
    public const string DEAD_PLAYER_STATE = "dead";
    public const string BITE_INFECTION = "bite";
    public const string HIDDEN_INFECTION = "hidden";
    public const string SAVED_RESULT = "ok";
    public const string SAVED_LIVE_RESULT = "ok:live";
    public const string SKIPPED_RESULT_PREFIX = "skipped:";
    public const string SKIPPED_DEAD_RESULT = "skipped:dead";

    private const char KEY_VALUE_SEPARATOR = '=';
    private const char LINE_SEPARATOR = '\n';
    private const char REPLACEMENT_CHARACTER = '?';
    private const char NUMBERED_KEY_SEPARATOR = '.';

    public static bool TryParse(ReadOnlySpan<char> text, out Dictionary<string, string> valueMap)
    {
        valueMap = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (ReadOnlySpan<char> line in text.EnumerateLines())
        {
            int separatorIndex = line.IndexOf(KEY_VALUE_SEPARATOR);

            if (separatorIndex <= 0)
            {
                continue;
            }

            valueMap[line[..separatorIndex].Trim().ToString()] = line[(separatorIndex + 1)..].Trim().ToString();
        }

        return valueMap.TryGetValue(TERMINATOR_KEY, out string? terminator) && terminator == TERMINATOR_VALUE;
    }

    public static string Format(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        StringBuilder text = new();

        foreach (KeyValuePair<string, string> pair in pairs)
        {
            text.Append(pair.Key).Append(KEY_VALUE_SEPARATOR).Append(ToSingleLine(pair.Value)).Append(LINE_SEPARATOR);
        }

        return text.Append(TERMINATOR_KEY).Append(KEY_VALUE_SEPARATOR).Append(TERMINATOR_VALUE).Append(LINE_SEPARATOR).ToString();
    }

    public static string ToNumberedKey(int entryNumber, string key) =>
        string.Create(CultureInfo.InvariantCulture, $"{entryNumber}{NUMBERED_KEY_SEPARATOR}{key}");

    public static string ToText(PlayerState? playerState) => playerState switch
    {
        PlayerState.Alive => ALIVE_PLAYER_STATE,
        PlayerState.Dead => DEAD_PLAYER_STATE,
        PlayerState.Unknown or null => string.Empty,
        _ => throw new ArgumentOutOfRangeException(nameof(playerState), $"Not expected: {playerState}")
    };

    public static string ToText(CharacterInfection infection) => infection switch
    {
        CharacterInfection.Bite => BITE_INFECTION,
        CharacterInfection.Hidden => HIDDEN_INFECTION,
        _ => throw new ArgumentOutOfRangeException(nameof(infection), $"Not expected: {infection}")
    };

    public static string ToText(long number) => number.ToString(CultureInfo.InvariantCulture);

    public static long ReadLong(Dictionary<string, string> valueMap, string key) =>
        valueMap.TryGetValue(key, out string? text)
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
        && !double.IsNaN(number)
        && !double.IsInfinity(number)
            ? (long)number
            : 0;

    public static int? ReadOptionalInteger(Dictionary<string, string> valueMap, string key) =>
        valueMap.TryGetValue(key, out string? text)
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
        && double.IsFinite(number)
            ? (int)Math.Clamp(Math.Round(number), int.MinValue, int.MaxValue)
            : null;

    public static bool? ReadOptionalFlag(Dictionary<string, string> valueMap, string key) => ReadText(valueMap, key) switch
    {
        TRUE_VALUE => true,
        FALSE_VALUE => false,
        _ => null
    };

    public static string ToText(bool flag) => flag ? TRUE_VALUE : FALSE_VALUE;

    public static string ReadText(Dictionary<string, string> valueMap, string key) =>
        valueMap.TryGetValue(key, out string? text) ? text : string.Empty;

    public static PlayerState ReadPlayerState(Dictionary<string, string> valueMap) => ReadText(valueMap, PLAYER_STATE_KEY) switch
    {
        ALIVE_PLAYER_STATE => PlayerState.Alive,
        DEAD_PLAYER_STATE => PlayerState.Dead,
        _ => PlayerState.Unknown
    };

    public static CharacterInfection? ReadInfection(Dictionary<string, string> valueMap) => ReadText(valueMap, INFECTION_KEY) switch
    {
        BITE_INFECTION => CharacterInfection.Bite,
        HIDDEN_INFECTION => CharacterInfection.Hidden,
        _ => null
    };

    private static string ToSingleLine(string value) => string.Create(value.Length, value, static (characters, source) =>
    {
        for (int index = 0; index < characters.Length; index++)
        {
            char character = source[index];
            characters[index] = char.IsControl(character) ? REPLACEMENT_CHARACTER : character;
        }
    });
}
