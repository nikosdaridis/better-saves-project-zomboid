using BetterSaves.Domain;

namespace BetterSaves.Configuration;

public sealed record BetterSavesPaths
{
    public const string HOME_ENVIRONMENT_VARIABLE = "BETTER_SAVES_HOME";
    public const string CONFIGURATION_FILE_NAME = "config.json";

    private const string HOME_DIRECTORY_NAME = "BetterSaves";
    private const string STATUS_FILE_NAME = "status.json";
    private const string LOG_DIRECTORY_NAME = "logs";
    private const string COMMAND_DIRECTORY_NAME = "commands";
    private const string UPDATE_DIRECTORY_NAME = "update";
    private const string BACKUP_DIRECTORY_NAME = "backups";
    private const string ZOMBOID_DIRECTORY_NAME = "Zomboid";
    private const string SAVES_DIRECTORY_NAME = "Saves";
    private const string LUA_DIRECTORY_NAME = "Lua";
    private const string MOD_STORAGE_DIRECTORY_NAME = "mod_storage";
    private const string MOD_STORAGE_NAME = "bettersaves";
    private const string MOD_CHANNEL_DIRECTORY_NAME = "BetterSaves";
    private const string RESTORE_STAGING_DIRECTORY_NAME = "BetterSavesRestore";

    public required string HomeDirectoryPath { get; init; }

    public required string ConfigurationFilePath { get; init; }

    public required string StatusFilePath { get; init; }

    public required string LogDirectoryPath { get; init; }

    public required string CommandDirectoryPath { get; init; }

    public required string UpdateDirectoryPath { get; init; }

    public required string BackupRootPath { get; init; }

    public required string ZomboidUserPath { get; init; }

    public required string SavesRootPath { get; init; }

    public required string ModChannelDirectoryPath { get; init; }

    public required string ModStorageRootPath { get; init; }

    public required string ModStorageChannelDirectoryPath { get; init; }

    /// <summary>
    /// On the same volume as the saves, so the final swap is a rename.
    /// </summary>
    public required string RestoreStagingRootPath { get; init; }

    public static string DefaultHomeDirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), HOME_DIRECTORY_NAME);

    public static string ResolveHomeDirectoryPath() =>
        ResolveHomeDirectoryPath(
            Environment.GetEnvironmentVariable(HOME_ENVIRONMENT_VARIABLE),
            AppContext.BaseDirectory,
            DefaultHomeDirectoryPath);

    internal static string ResolveHomeDirectoryPath(string? overridePath, string programDirectoryPath, string defaultHomeDirectoryPath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return Path.GetFullPath(overridePath);
        }

        // The installer empties the program folder on each update, so only a portable copy keeps its settings there.
        string trimmedProgramDirectoryPath = Path.TrimEndingDirectorySeparator(programDirectoryPath);

        return File.Exists(GetConfigurationFilePath(trimmedProgramDirectoryPath))
            ? trimmedProgramDirectoryPath
            : defaultHomeDirectoryPath;
    }

    public static string GetConfigurationFilePath(string homeDirectoryPath) =>
        Path.Combine(homeDirectoryPath, CONFIGURATION_FILE_NAME);

    public static BetterSavesPaths Resolve(string homeDirectoryPath, BetterSavesOptions options)
    {
        string zomboidUserPath = string.IsNullOrWhiteSpace(options.ZomboidUserPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ZOMBOID_DIRECTORY_NAME)
            : Path.GetFullPath(options.ZomboidUserPath);

        string backupRootPath = string.IsNullOrWhiteSpace(options.BackupRootPath)
            ? Path.Combine(homeDirectoryPath, BACKUP_DIRECTORY_NAME)
            : Path.GetFullPath(options.BackupRootPath);

        string modStorageRootPath = Path.Combine(zomboidUserPath, MOD_STORAGE_DIRECTORY_NAME);

        return new BetterSavesPaths
        {
            HomeDirectoryPath = homeDirectoryPath,
            ConfigurationFilePath = GetConfigurationFilePath(homeDirectoryPath),
            StatusFilePath = Path.Combine(homeDirectoryPath, STATUS_FILE_NAME),
            LogDirectoryPath = Path.Combine(homeDirectoryPath, LOG_DIRECTORY_NAME),
            CommandDirectoryPath = Path.Combine(homeDirectoryPath, COMMAND_DIRECTORY_NAME),
            UpdateDirectoryPath = Path.Combine(homeDirectoryPath, UPDATE_DIRECTORY_NAME),
            BackupRootPath = backupRootPath,
            ZomboidUserPath = zomboidUserPath,
            SavesRootPath = Path.Combine(zomboidUserPath, SAVES_DIRECTORY_NAME),
            ModChannelDirectoryPath = Path.Combine(zomboidUserPath, LUA_DIRECTORY_NAME, MOD_CHANNEL_DIRECTORY_NAME),
            ModStorageRootPath = modStorageRootPath,
            ModStorageChannelDirectoryPath = Path.Combine(modStorageRootPath, MOD_STORAGE_NAME, MOD_CHANNEL_DIRECTORY_NAME),
            RestoreStagingRootPath = Path.Combine(zomboidUserPath, RESTORE_STAGING_DIRECTORY_NAME)
        };
    }

    public string GetSaveDirectoryPath(SaveIdentity identity) =>
        Path.Combine(SavesRootPath, identity.GameMode, identity.SaveName);

    public string GetBackupDirectoryPath(SaveIdentity identity) =>
        Path.Combine(BackupRootPath, identity.GameMode, identity.SaveName);
}
