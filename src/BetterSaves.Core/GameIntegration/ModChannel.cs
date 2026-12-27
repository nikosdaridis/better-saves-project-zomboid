using System.Text;
using BetterSaves.Domain;
using BetterSaves.Storage;

namespace BetterSaves.GameIntegration;

/// <summary>
/// The folder in the mod's storage may be null, and only the game makes it, so it is written only while it exists.
/// </summary>
public sealed class ModChannel(string channelDirectoryPath, string? storageChannelDirectoryPath = null)
{
    // The game's reader takes no byte order mark.
    private static readonly UTF8Encoding FILE_ENCODING = new(encoderShouldEmitUTF8Identifier: false);

    private ModReport? _lastReport;

    /// <summary>
    /// The folder in the game's Lua folder, which every file path below names.
    /// </summary>
    public string DirectoryPath { get; } = channelDirectoryPath;

    public string? StorageDirectoryPath { get; } = storageChannelDirectoryPath;

    public string ReportFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.MOD_FILE_NAME);

    public string AnnouncementFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.WATCHER_FILE_NAME);

    public string SettingsFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.SETTINGS_FILE_NAME);

    public string CommandFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.COMMAND_FILE_NAME);

    public string BackupListFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.BACKUPS_FILE_NAME);

    public string ReleaseFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.RELEASE_FILE_NAME);

    public string LogFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.LOG_FILE_NAME);

    public string DeletedSavesFilePath { get; } = Path.Combine(channelDirectoryPath, ModProtocol.DELETED_SAVES_FILE_NAME);

    public ModCommand? TryReadCommand() =>
        TryReadValues(CommandFilePath) is Dictionary<string, string> valueMap && ModCommand.TryCreate(valueMap, out ModCommand? command)
            ? command
            : null;

    /// <summary>
    /// Returns the saves that the player has deleted in the game since the last call.
    /// </summary>
    public IReadOnlyList<SaveIdentity> TakeDeletedSaves()
    {
        if (TryReadValues(DeletedSavesFilePath) is not Dictionary<string, string> valueMap || DeletedSavesMessage.Read(valueMap) is not { Count: > 0 } deletedSaves)
        {
            return [];
        }

        // Nothing is taken while the file cannot be emptied, or the same saves would be taken on every call.
        return TryWriteValues(DeletedSavesFilePath, DeletedSavesMessage.EMPTY) ? deletedSaves : [];
    }

    public HelperRelease? TryReadHelperRelease() =>
        TryReadValues(ReleaseFilePath) is Dictionary<string, string> valueMap ? HelperRelease.TryCreate(valueMap) : null;

    public AnnouncedCommand? TryReadAnnouncedCommand() =>
        TryReadValues(AnnouncementFilePath) is Dictionary<string, string> valueMap ? AnnouncedCommand.TryCreate(valueMap) : null;

    /// <summary>
    /// True only when every folder that exists holds the list.
    /// </summary>
    public bool HasBackupList() =>
        File.Exists(BackupListFilePath)
        && (StorageDirectoryPath is null
            || !Directory.Exists(StorageDirectoryPath)
            || File.Exists(Path.Combine(StorageDirectoryPath, ModProtocol.BACKUPS_FILE_NAME)));

    /// <summary>
    /// The listings must come save after save, each save's newest first.
    /// </summary>
    public bool TryWriteBackupList(long revision, IReadOnlyList<BackupListing> listings, TimeZoneInfo localTimeZone)
    {
        List<KeyValuePair<string, string>> pairs =
        [
            new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION)),
            new(ModProtocol.REVISION_KEY, ModProtocol.ToText(revision)),
            .. BackupListMessage.ToEntryPairs(listings, localTimeZone)
        ];

        return TryWriteValues(BackupListFilePath, pairs);
    }

    /// <summary>
    /// Returns the report before while the game rewrites the file, so a report's age says whether the mod still answers.
    /// </summary>
    public ModReport? TryReadReport()
    {
        if (TryReadValues(ReportFilePath) is Dictionary<string, string> valueMap && ModReport.TryCreate(valueMap, out ModReport? report))
        {
            _lastReport = report;
        }

        return _lastReport;
    }

    public ModSettingsChange? TryReadSettingsChange() =>
        TryReadValues(SettingsFilePath) is Dictionary<string, string> valueMap && ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change)
            ? change
            : null;

    public bool TryWriteAnnouncement(WatcherAnnouncement announcement) =>
        TryWriteValues(AnnouncementFilePath, announcement.ToPairs());

    public RecentLines? TryReadRecentLines() =>
        TryReadValues(LogFilePath) is Dictionary<string, string> valueMap ? RecentLines.Create(valueMap) : null;

    public bool TryWriteRecentLines(RecentLines recentLines) => TryWriteValues(LogFilePath, recentLines.ToPairs());

    private bool TryWriteValues(string filePath, IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        byte[] fileBytes = FILE_ENCODING.GetBytes(ModProtocol.Format(pairs));
        bool wasWritten = TryWriteFile(DirectoryPath, filePath, fileBytes);

        // The game makes the mod's storage, so the watcher never makes it on a game that has none.
        if (StorageDirectoryPath is not null && Directory.Exists(StorageDirectoryPath))
        {
            wasWritten &= TryWriteFile(StorageDirectoryPath, Path.Combine(StorageDirectoryPath, Path.GetFileName(filePath)), fileBytes);
        }

        return wasWritten;
    }

    private static bool TryWriteFile(string directoryPath, string filePath, byte[] fileBytes)
    {
        try
        {
            Directory.CreateDirectory(directoryPath);

            using FileStream file = new(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            file.Write(fileBytes);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string ChooseNewerCopy(string filePath)
    {
        if (StorageDirectoryPath is null)
        {
            return filePath;
        }

        string storageFilePath = Path.Combine(StorageDirectoryPath, Path.GetFileName(filePath));

        // Both copies can carry the same time, and the storage is always written last.
        return File.GetLastWriteTimeUtc(storageFilePath) >= File.GetLastWriteTimeUtc(filePath) ? storageFilePath : filePath;
    }

    private Dictionary<string, string>? TryReadValues(string filePath)
    {
        try
        {
            // The mod must be able to rewrite the file at any moment, so nothing is held back from it.
            using FileStream modFile = new(ChooseNewerCopy(filePath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader modFileReader = new(modFile, FILE_ENCODING);

            return ModProtocol.TryParse(modFileReader.ReadToEnd(), out Dictionary<string, string> valueMap) ? valueMap : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
