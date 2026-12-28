using System.Text.Json.Serialization;

namespace BetterSaves.Configuration;

public sealed record BetterSavesOptions
{
    private const int DEFAULT_BACKUP_INTERVAL_SECONDS = 60;
    private const int MINIMUM_BACKUP_INTERVAL_SECONDS = 30;
    private const int MAXIMUM_BACKUP_INTERVAL_SECONDS = 24 * 60 * 60;
    private const int MINIMUM_BACKUP_COUNT = 1;
    private const int MAXIMUM_BACKUP_COUNT = 1000;
    private const int MAXIMUM_DAILY_BACKUP_COUNT = 365;
    private const int MAXIMUM_PRE_RESTORE_BACKUP_COUNT = 100;
    private const int MINIMUM_LOG_RETENTION_DAYS = 1;
    private const int MAXIMUM_LOG_RETENTION_DAYS = 365;
    private const string DEFAULT_GAME_PROCESS_NAME = "ProjectZomboid64";
    private const string MULTIPLAYER_GAME_MODE = "Multiplayer";

    public int BackupIntervalSeconds { get; init; } = DEFAULT_BACKUP_INTERVAL_SECONDS;

    /// <summary>
    /// How many of the newest backups each save keeps.
    /// </summary>
    public int MaxBackupCount { get; init; } = 50;

    /// <summary>
    /// For how many older days the newest backup of each day is kept on top of <see cref="MaxBackupCount"/>.
    /// </summary>
    public int DailyBackupCount { get; init; } = 7;

    public int PreRestoreBackupCount { get; init; } = 3;

    /// <summary>
    /// Empty means the <c>Zomboid</c> folder in the user profile.
    /// </summary>
    public string ZomboidUserPath { get; init; } = string.Empty;

    /// <summary>
    /// Empty means the <c>backups</c> folder in the home folder.
    /// </summary>
    public string BackupRootPath { get; init; } = string.Empty;

    public bool SaveGameBeforeBackup { get; init; } = true;

    /// <summary>
    /// The number of the last change from the game's options page written into this file.
    /// </summary>
    public long ModSettingsRevision { get; init; }

    /// <summary>
    /// Warnings show even when this is off.
    /// </summary>
    public bool ShowInGameNotices { get; init; } = true;

    /// <summary>
    /// The process name without <c>.exe</c>.
    /// </summary>
    public string GameProcessName { get; init; } = DEFAULT_GAME_PROCESS_NAME;

    public IReadOnlyList<string> ExcludedGameModes { get; init; } = [MULTIPLAYER_GAME_MODE];

    public int LogRetentionDays { get; init; } = 14;

    /// <summary>
    /// It counts only for a game that was deleted on the game's own Load screen.
    /// </summary>
    public bool DeleteBackupsOfDeletedGames { get; init; } = true;

    /// <summary>
    /// When this is off, the helper never goes online.
    /// </summary>
    public bool UpdateAutomatically { get; init; } = true;

    [JsonIgnore]
    public TimeSpan BackupInterval => TimeSpan.FromSeconds(BackupIntervalSeconds);

    public BetterSavesOptions Normalize() => this with
    {
        BackupIntervalSeconds = Math.Clamp(BackupIntervalSeconds, MINIMUM_BACKUP_INTERVAL_SECONDS, MAXIMUM_BACKUP_INTERVAL_SECONDS),
        MaxBackupCount = Math.Clamp(MaxBackupCount, MINIMUM_BACKUP_COUNT, MAXIMUM_BACKUP_COUNT),
        DailyBackupCount = Math.Clamp(DailyBackupCount, 0, MAXIMUM_DAILY_BACKUP_COUNT),
        PreRestoreBackupCount = Math.Clamp(PreRestoreBackupCount, MINIMUM_BACKUP_COUNT, MAXIMUM_PRE_RESTORE_BACKUP_COUNT),
        ModSettingsRevision = Math.Max(ModSettingsRevision, 0),
        ZomboidUserPath = ZomboidUserPath?.Trim() ?? string.Empty,
        BackupRootPath = BackupRootPath?.Trim() ?? string.Empty,
        GameProcessName = string.IsNullOrWhiteSpace(GameProcessName) ? DEFAULT_GAME_PROCESS_NAME : GameProcessName.Trim(),
        ExcludedGameModes = ExcludedGameModes ?? [],
        LogRetentionDays = Math.Clamp(LogRetentionDays, MINIMUM_LOG_RETENTION_DAYS, MAXIMUM_LOG_RETENTION_DAYS)
    };
}
