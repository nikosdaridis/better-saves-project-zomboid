using System.Globalization;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModChannelTests : IDisposable
{
    private const string LUA_FOLDER_SAVE_NAME = "SaveInTheLuaFolder";
    private const string STORAGE_SAVE_NAME = "SaveInTheModStorage";
    private const long BACKUP_LIST_REVISION = 7;
    private const long HEARTBEAT_UNIX_MILLISECONDS = 1_797_271_383_556;

    private static readonly DateTime EARLIER_WRITE_TIME_UTC = new(2026, 12, 11, 21, 19, 0, DateTimeKind.Utc);
    private static readonly DateTime LATER_WRITE_TIME_UTC = new(2026, 12, 14, 20, 3, 0, DateTimeKind.Utc);

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;

    public ModChannelTests() =>
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath, _workspace.Paths.ModStorageChannelDirectoryPath);

    private string LuaChannelDirectoryPath => _workspace.Paths.ModChannelDirectoryPath;

    private string StorageChannelDirectoryPath => _workspace.Paths.ModStorageChannelDirectoryPath;

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void AfterTheGameUpdateTheReportInTheModStorageIsReadOverTheOldOneInTheLuaFolder()
    {
        WriteReport(LuaChannelDirectoryPath, LUA_FOLDER_SAVE_NAME, EARLIER_WRITE_TIME_UTC);
        WriteReport(StorageChannelDirectoryPath, STORAGE_SAVE_NAME, LATER_WRITE_TIME_UTC);

        Assert.Equal(STORAGE_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);
    }

    [Fact]
    public void BackOnAnOlderGameTheReportInTheLuaFolderIsReadOverTheOldOneInTheModStorage()
    {
        WriteReport(StorageChannelDirectoryPath, STORAGE_SAVE_NAME, EARLIER_WRITE_TIME_UTC);
        WriteReport(LuaChannelDirectoryPath, LUA_FOLDER_SAVE_NAME, LATER_WRITE_TIME_UTC);

        Assert.Equal(LUA_FOLDER_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);
    }

    [Fact]
    public void OfTwoReportsWrittenAtTheSameTimeTheOneInTheModStorageIsRead()
    {
        WriteReport(LuaChannelDirectoryPath, LUA_FOLDER_SAVE_NAME, LATER_WRITE_TIME_UTC);
        WriteReport(StorageChannelDirectoryPath, STORAGE_SAVE_NAME, LATER_WRITE_TIME_UTC);

        Assert.Equal(STORAGE_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);
    }

    [Fact]
    public void AReportThatIsOnlyInTheModStorageIsReadFromThere()
    {
        WriteReport(StorageChannelDirectoryPath, STORAGE_SAVE_NAME, LATER_WRITE_TIME_UTC);

        Assert.False(File.Exists(_channel.ReportFilePath));
        Assert.Equal(STORAGE_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);
    }

    [Fact]
    public void ANewestCopyThatIsStillBeingWrittenIsWaitedForAndTheOlderCopyIsNotReadInstead()
    {
        WriteReport(LuaChannelDirectoryPath, LUA_FOLDER_SAVE_NAME, EARLIER_WRITE_TIME_UTC);
        WriteReport(StorageChannelDirectoryPath, STORAGE_SAVE_NAME, LATER_WRITE_TIME_UTC, isFinished: false);

        Assert.Null(_channel.TryReadReport());
    }

    [Fact]
    public void WhileTheGameRewritesTheReportTheOneBeforeStillCounts()
    {
        const string NEXT_SAVE_NAME = "TheNextSave";

        WriteReport(LuaChannelDirectoryPath, LUA_FOLDER_SAVE_NAME, EARLIER_WRITE_TIME_UTC);
        Assert.Equal(LUA_FOLDER_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);

        WriteReport(LuaChannelDirectoryPath, NEXT_SAVE_NAME, LATER_WRITE_TIME_UTC, isFinished: false);
        Assert.Equal(LUA_FOLDER_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);

        WriteReport(LuaChannelDirectoryPath, NEXT_SAVE_NAME, LATER_WRITE_TIME_UTC);
        Assert.Equal(NEXT_SAVE_NAME, _channel.TryReadReport()?.Identity.SaveName);
    }

    [Fact]
    public void OnceTheGameHasMadeTheModStorageTheWatchersFilesGoIntoBothFolders()
    {
        Directory.CreateDirectory(StorageChannelDirectoryPath);

        Assert.True(_channel.TryWriteAnnouncement(Announcement()));
        Assert.True(_channel.TryWriteBackupList(BACKUP_LIST_REVISION, [], TimeZoneInfo.Utc));
        Assert.True(_channel.TryWriteRecentLines(new RecentLines(["A problem."], ["A line."])));

        string[] watcherFileNames = [ModProtocol.WATCHER_FILE_NAME, ModProtocol.BACKUPS_FILE_NAME, ModProtocol.LOG_FILE_NAME];
        foreach (string fileName in watcherFileNames)
        {
            Assert.Equal(
                File.ReadAllBytes(Path.Combine(LuaChannelDirectoryPath, fileName)),
                File.ReadAllBytes(Path.Combine(StorageChannelDirectoryPath, fileName)));
        }
    }

    [Fact]
    public void TheWatcherNeverMakesTheModStorageItself()
    {
        Assert.True(_channel.TryWriteAnnouncement(Announcement()));

        Assert.True(File.Exists(_channel.AnnouncementFilePath));
        Assert.False(Directory.Exists(_workspace.Paths.ModStorageRootPath));
    }

    [Fact]
    public void TheListOfBackupsCountsAsWrittenOnlyOnceEveryFolderThatExistsHasIt()
    {
        Assert.True(_channel.TryWriteBackupList(BACKUP_LIST_REVISION, [], TimeZoneInfo.Utc));
        Assert.True(_channel.HasBackupList());

        // The game has made the mod's storage since, and finds no list there yet.
        Directory.CreateDirectory(StorageChannelDirectoryPath);
        Assert.False(_channel.HasBackupList());

        Assert.True(_channel.TryWriteBackupList(BACKUP_LIST_REVISION, [], TimeZoneInfo.Utc));
        Assert.True(_channel.HasBackupList());
    }

    [Fact]
    public void TheSavesDeletedInTheGameAreTakenOnceFromWhicheverFolderTheGameUses()
    {
        WriteDeletedSaves(StorageChannelDirectoryPath, $"{TestWorkspace.GAME_MODE}/{LUA_FOLDER_SAVE_NAME}", $"{TestWorkspace.GAME_MODE}/{STORAGE_SAVE_NAME}");

        Assert.Equal(
            [new SaveIdentity(TestWorkspace.GAME_MODE, LUA_FOLDER_SAVE_NAME), new SaveIdentity(TestWorkspace.GAME_MODE, STORAGE_SAVE_NAME)],
            _channel.TakeDeletedSaves());
        Assert.Empty(_channel.TakeDeletedSaves());
    }

    [Fact]
    public void ASaveThatIsNoPlainFolderIsSkippedAndTheNextOneTaken()
    {
        WriteDeletedSaves(LuaChannelDirectoryPath, @"Sandbox/..\..", TestWorkspace.GAME_MODE, $"{TestWorkspace.GAME_MODE}/{LUA_FOLDER_SAVE_NAME}");

        Assert.Equal([new SaveIdentity(TestWorkspace.GAME_MODE, LUA_FOLDER_SAVE_NAME)], _channel.TakeDeletedSaves());
    }

    [Fact]
    public void NoDeletedSaveIsTakenWhileTheFileCannotBeEmptied()
    {
        string filePath = WriteDeletedSaves(LuaChannelDirectoryPath, $"{TestWorkspace.GAME_MODE}/{LUA_FOLDER_SAVE_NAME}");

        using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Empty(_channel.TakeDeletedSaves());
        }

        Assert.Single(_channel.TakeDeletedSaves());
    }

    private static string WriteDeletedSaves(string directoryPath, params string[] saveTexts)
    {
        List<KeyValuePair<string, string>> pairs = [new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION))];

        for (int saveIndex = 0; saveIndex < saveTexts.Length; saveIndex++)
        {
            pairs.Add(new(ModProtocol.ToNumberedKey(saveIndex + 1, ModProtocol.BACKUP_SAVE_KEY), saveTexts[saveIndex]));
        }

        string filePath = Path.Combine(directoryPath, ModProtocol.DELETED_SAVES_FILE_NAME);
        Directory.CreateDirectory(directoryPath);
        File.WriteAllText(filePath, ModProtocol.Format(pairs));
        return filePath;
    }

    private static WatcherAnnouncement Announcement() => new()
    {
        HeartbeatUnixMilliseconds = HEARTBEAT_UNIX_MILLISECONDS,
        Settings = new BetterSavesOptions()
    };

    /// <summary>
    /// A report that is not finished lacks its terminator line, as one the game is still writing.
    /// </summary>
    private static void WriteReport(string directoryPath, string saveName, DateTime writeTimeUtc, bool isFinished = true)
    {
        string reportText = ModProtocol.Format(
        [
            new(ModProtocol.PROTOCOL_KEY, ModProtocol.PROTOCOL_VERSION.ToString(CultureInfo.InvariantCulture)),
            new(ModProtocol.GAME_MODE_KEY, TestWorkspace.GAME_MODE),
            new(ModProtocol.SAVE_NAME_KEY, saveName)
        ]);
        string terminatorLine = $"{ModProtocol.TERMINATOR_KEY}={ModProtocol.TERMINATOR_VALUE}";
        string filePath = Path.Combine(directoryPath, ModProtocol.MOD_FILE_NAME);

        Directory.CreateDirectory(directoryPath);
        File.WriteAllText(filePath, isFinished ? reportText : reportText[..reportText.LastIndexOf(terminatorLine, StringComparison.Ordinal)]);
        File.SetLastWriteTimeUtc(filePath, writeTimeUtc);
    }
}
