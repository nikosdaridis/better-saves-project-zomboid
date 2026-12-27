using System.IO.Compression;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;
using BetterSaves.Tests.GameIntegration;

namespace BetterSaves.Tests.Watching;

public sealed class InGameCommandTests
{
    private const string DATABASE_FILE_NAME = "players.db";
    private const string HOT_SAVED_FILE_NAME = "map_t.bin";
    private const string FULL_SAVED_FILE_NAME = "gos_farming.bin";
    private const string PROTECTED_HEALTH = "protected";
    private const string DONE_STAGE = "done";
    private const string FAILED_STAGE = "failed";
    private const string BUSY_WATCHER_TEXT = "Finishing a backup first";

    private const string BUSY_FILE_NAME = "chunkdata_busy.bin";

    // Added to the mod's clock, the first outlasts its wait for an answer and the second its wait for a busy watcher.
    private const long PAST_ANSWER_TIMEOUT_MILLISECONDS = 16_000;
    private const long PAST_EVERY_WAIT_MILLISECONDS = 240_000;

    private static readonly TimeSpan NO_BACKUP_OBSERVATION_TIME = TimeSpan.FromSeconds(2);

    // Long enough that the tests always end the wait for a quiet moment themselves.
    private static readonly WatcherTimings BUSY_WATCHER_TIMINGS = WatcherTestTimings.FAST with { QuietWaitTimeout = TimeSpan.FromSeconds(30) };

    [Fact]
    public void TheModHasTheBackupsTheWatcherMadeAndKnowsThatItIsProtected()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        string saveKey = workspace.Identity.ToString();

        ModBackupRow row = Waiting.For(
            () => game.Mod.GetBackups(saveKey) is [ModBackupRow newestRow, ..] ? newestRow : null,
            $"The mod never had the backup in its list. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(saveKey, game.Mod.GetLoadedSave());
        Assert.Equal(backup.FileName, row.File);
        Assert.Equal("scheduled", row.Why);
        Assert.Equal("live", row.Completeness);
        Assert.Equal(backup.SizeBytes, row.SizeBytes);
        Assert.Equal("alive", row.PlayerState);
        Assert.Equal($"{ModScriptHost.CHARACTER_FORENAME} {ModScriptHost.CHARACTER_SURNAME}", row.CharacterName);
        Assert.Equal(ModScriptHost.GAME_DATE_TEXT, row.GameDateText);
        Assert.Equal("just now", game.Mod.DescribeAge(row.UnixMilliseconds));
        Waiting.Until(() => game.Mod.GetHealth() == PROTECTED_HEALTH, $"The mod never saw the watcher as alive and current. It says: {game.Mod.GetHealth()}.");
    }

    [Fact]
    public void BackUpNowInTheGameMakesABackupAndTheListGrows()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        watcher.WaitForBackups(1);
        string saveKey = workspace.Identity.ToString();

        Assert.True(game.Mod.BackUpNow().WasAsked);

        Waiting.Until(
            () => game.Mod.GetActivity() is { Stage: DONE_STAGE },
            $"The mod never heard that the backup was made. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");
        Waiting.Until(
            () => game.Mod.GetBackups(saveKey) is [{ Why: "manual", Completeness: "live" }, _],
            "The backup that was asked for never showed up at the top of the mod's list.");

        Assert.Equal(0, game.Mod.SaveGameCallCount);
        Assert.Equal(game.Mod.LiveSaveFrameCount * 2, game.Mod.SavedLiveSaveParts.Count);
        Assert.False(game.Mod.IsBusy());
    }

    [Fact]
    public void OpenFolderInTheGameShowsTheBackupsOfTheSaveWithThePickedOneSelected()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor pickedBackup = watcher.WaitForBackups(1)[0];

        Assert.True(game.Mod.OpenBackupFolder(workspace.Identity.ToString(), pickedBackup.FileName).WasAsked);

        Waiting.Until(
            () => game.Mod.GetActivity() is { Stage: DONE_STAGE },
            $"The mod never heard that the folder was shown. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal([RecordingFileExplorer.FILE_PREFIX + pickedBackup.FilePath], watcher.FileExplorer.ShownPaths);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReportOfAProblemHoldsTheLinesOfTheHelpersLogAndNoFolderOfThePlayer(bool hasModStorage)
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace, hasModStorage);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        game.Mod.Evaluate("require 'BetterSaves/BetterSavesReport'");

        string report = Waiting.For(
            () => game.Mod.Evaluate($"return BetterSaves.composeProblemReport('{workspace.Identity}')").String is string text && text.Contains(backup.FileName, StringComparison.Ordinal) ? text : null,
            $"The backup never showed up in the report. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Contains(" INFO  Watcher started. Home %USERPROFILE%", report, StringComparison.Ordinal);
        Assert.Contains("\nLast warnings and errors\nnone\n", report, StringComparison.Ordinal);
        Assert.DoesNotContain(workspace.RootPath, report, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ASaveWithoutBackupsGetsTheFolderOfEverySaveAndAFailureIsSaid()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        string saveWithoutBackups = new SaveIdentity(workspace.Identity.GameMode, "NoBackupsYet").ToString();

        Assert.True(game.Mod.OpenBackupFolder(saveWithoutBackups, string.Empty).WasAsked);

        Waiting.Until(
            () => game.Mod.GetActivity() is { Stage: DONE_STAGE },
            $"The mod never heard that the folder was shown. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal([RecordingFileExplorer.DIRECTORY_PREFIX + workspace.Paths.BackupRootPath], watcher.FileExplorer.ShownPaths);

        watcher.FileExplorer.IsBroken = true;

        Assert.True(game.Mod.OpenBackupFolder(saveWithoutBackups, string.Empty).WasAsked);

        Waiting.Until(
            () => game.Mod.GetActivity() is { Stage: FAILED_STAGE },
            $"The mod never heard that the folder could not be shown. It says: {game.Mod.GetActivity()}.");

        Assert.Equal("Better Saves could not open File Explorer.", game.Mod.GetActivity()?.Text);
        Assert.False(game.Mod.IsBusy());
    }

    [Fact]
    public void ARestoreAskedForInsideASaveSwapsItAtTheMainMenuAndLoadsItAgain()
    {
        byte[] contentPlayedAfterTheBackup = [9, 9, 9];
        byte[] contentOfTheLastSaveOnTheWayOut = [8, 8, 8];

        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        Dictionary<string, byte[]> backedUpContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        string saveKey = workspace.Identity.ToString();

        // The game keeps this file open for as long as it has the save loaded.
        FileStream openDatabase = new(Path.Combine(workspace.SaveDirectoryPath, DATABASE_FILE_NAME), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        try
        {
            workspace.WriteSaveFile(HOT_SAVED_FILE_NAME, contentPlayedAfterTheBackup);

            Assert.True(game.Mod.Restore(saveKey, backup.FileName).WasAsked);

            Waiting.Until(
                () => game.Mod.ExitToMenuCallCount == 1,
                $"The mod never sent the game to its main menu. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

            // On the way out the game writes its last save, so the backup must not be in place yet.
            workspace.WriteSaveFile(HOT_SAVED_FILE_NAME, contentOfTheLastSaveOnTheWayOut);
        }
        finally
        {
            openDatabase.Dispose();
        }

        game.EnterMainMenu();

        Waiting.Until(
            () => game.Mod.LoadedSaves.Count > 0,
            $"The mod never loaded the save again. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal([saveKey], game.Mod.LoadedSaves);
        AssertSameTree(backedUpContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));

        BackupDescriptor safetyBackup = Waiting.For(
            () => workspace.Repository.ListBackups(workspace.Identity).Find(static candidate => candidate.Kind == BackupKind.PreRestore),
            $"The save that was replaced was never packed into a safety backup. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(contentOfTheLastSaveOnTheWayOut, ReadArchivedBytes(safetyBackup.FilePath, HOT_SAVED_FILE_NAME));

        // The scripts are loaded anew here, and nothing of the restore may happen twice.
        game.LoadSave();
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Empty(game.Mod.LoadedSaves);
        Assert.Equal(0, game.Mod.ExitToMenuCallCount);
        Assert.False(game.Mod.IsBusy());
        AssertSameTree(backedUpContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Equal(2, workspace.Repository.ListBackups(workspace.Identity).Count);
    }

    [Fact]
    public void AGoBackAskedForWhileTheWatcherIsBusyIsWaitedForAndThenCarriedOut()
    {
        byte[] contentOfTheLastSaveOnTheWayOut = [8, 8, 8];

        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, BUSY_WATCHER_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        Dictionary<string, byte[]> backedUpContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        string saveKey = workspace.Identity.ToString();
        FileStream openDatabase = new(Path.Combine(workspace.SaveDirectoryPath, DATABASE_FILE_NAME), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        try
        {
            using (MakeWatcherBusy(workspace, game, watcher))
            {
                Assert.True(game.Mod.Restore(saveKey, backup.FileName).WasAsked);

                game.Mod.Clock = static () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + PAST_ANSWER_TIMEOUT_MILLISECONDS;

                Waiting.Until(
                    () => game.Mod.GetActivity() is { Text: string text } && text.Contains(BUSY_WATCHER_TEXT, StringComparison.Ordinal),
                    $"The mod never said that it waits for the busy watcher. It says: {game.Mod.GetActivity()}.");

                Assert.True(game.Mod.IsBusy());
                Assert.Equal(0, game.Mod.ExitToMenuCallCount);
            }

            Waiting.Until(
                () => game.Mod.ExitToMenuCallCount == 1,
                $"The mod never sent the game to its main menu. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

            workspace.WriteSaveFile(HOT_SAVED_FILE_NAME, contentOfTheLastSaveOnTheWayOut);
        }
        finally
        {
            openDatabase.Dispose();
        }

        game.EnterMainMenu();

        Waiting.Until(
            () => game.Mod.LoadedSaves.Count > 0,
            $"The mod never loaded the save again. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal([saveKey], game.Mod.LoadedSaves);
        AssertSameTree(backedUpContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AGoBackTheGameGaveUpOnDoesNotHappenWhenTheSaveIsLeftLater()
    {
        byte[] contentOfTheLastSaveOnTheWayOut = [8, 8, 8];

        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, BUSY_WATCHER_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        string saveKey = workspace.Identity.ToString();
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        FileStream openDatabase = new(Path.Combine(workspace.SaveDirectoryPath, DATABASE_FILE_NAME), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        try
        {
            long commandId;

            using (MakeWatcherBusy(workspace, game, watcher))
            {
                Assert.True(game.Mod.Restore(saveKey, backup.FileName).WasAsked);
                commandId = channel.TryReadCommand()?.CommandId ?? 0;

                game.Mod.Clock = static () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + PAST_EVERY_WAIT_MILLISECONDS;

                Waiting.Until(
                    () => game.Mod.GetActivity() is { Stage: FAILED_STAGE },
                    $"The mod never gave up on the command. It says: {game.Mod.GetActivity()}.");

                Assert.Contains("Nothing was changed", game.Mod.GetActivity()?.Text, StringComparison.Ordinal);
                Assert.False(game.Mod.IsBusy());
                Assert.True(channel.TryReadCommand()?.IsHandledByMod);
            }

            Waiting.Until(
                () => channel.TryReadAnnouncedCommand() is { State: ModCommandState.Failed } answer && answer.CommandId == commandId,
                $"The watcher never answered the command the game gave up on. Its log:{Environment.NewLine}{watcher.Log}");

            workspace.WriteSaveFile(HOT_SAVED_FILE_NAME, contentOfTheLastSaveOnTheWayOut);
            Assert.Equal(0, game.Mod.ExitToMenuCallCount);
        }
        finally
        {
            openDatabase.Dispose();
        }

        game.EnterMainMenu();
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Equal(contentOfTheLastSaveOnTheWayOut, File.ReadAllBytes(Path.Combine(workspace.SaveDirectoryPath, HOT_SAVED_FILE_NAME)));
        Assert.DoesNotContain(workspace.Repository.ListBackups(workspace.Identity), static candidate => candidate.Kind == BackupKind.PreRestore);
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
        Assert.Empty(game.Mod.LoadedSaves);
    }

    [Fact]
    public void ARestoreAskedForInTheMainMenuIsDoneAtOnceAndLoadsNothing()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.EnterMainMenu();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        Dictionary<string, byte[]> backedUpContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        string saveKey = workspace.Identity.ToString();
        workspace.WriteSaveFile(HOT_SAVED_FILE_NAME, [9, 9, 9]);

        Waiting.Until(() => game.Mod.GetBackups(saveKey).Count == 1, "The mod never had the backup in its list in the main menu.");

        Assert.True(game.Mod.Restore(saveKey, backup.FileName).WasAsked);

        Waiting.Until(
            () => game.Mod.GetActivity() is { Stage: DONE_STAGE },
            $"The mod never heard that the backup is in place. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

        AssertSameTree(backedUpContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
        Assert.Empty(game.Mod.LoadedSaves);
        Assert.Equal(0, game.Mod.ExitToMenuCallCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGameDeletedOnTheLoadScreenCanBeBroughtBackAndItsBackupsCanBeDeleted(bool hasModStorage)
    {
        const string CLICK_YES = "TestUi.findOpen('ISModalRichText'):answer('YES')";
        const string DELETE_ON_LOAD_SCREEN = "TestUi.openLoadScreen() MainScreen.instance.loadScreen.deleteButton:forceClick() TestUi.findOpen('ISModalDialog'):answer('YES')";
        const string COUNTDOWN = "Game deleted. Its backups will be deleted in 30 days.";

        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        string listSave = $$"""TestUi.saves = { { folder = [[{{workspace.Identity.GameMode}}\{{workspace.Identity.SaveName}}]], gameMode = "{{workspace.Identity.GameMode}}", hasModList = true, isModActive = true } }""";
        ModScriptHost mod = new(
            Path.Combine(workspace.Paths.ZomboidUserPath, SimulatedGame.LUA_DIRECTORY_NAME),
            static () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            hasUserInterface: true,
            hasModStorage: hasModStorage)
        {
            OnDeleteSave = _ => Directory.Delete(workspace.SaveDirectoryPath, recursive: true)
        };
        mod.Evaluate(listSave);
        mod.EnterMainMenu();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        Dictionary<string, byte[]> backedUpContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        mod.Evaluate("MainScreen.instance.betterSavesButton:forceClick()");
        WaitForWindow("just now");

        mod.Evaluate(DELETE_ON_LOAD_SCREEN);
        WaitForWindow(COUNTDOWN);
        Assert.False(Directory.Exists(workspace.SaveDirectoryPath));

        mod.Evaluate(listSave);
        mod.Evaluate($"BetterSavesWindow.instance.restoreButton:forceClick() {CLICK_YES}");
        Assert.DoesNotContain("Game deleted", WaitForWindow("The backup is in place."), StringComparison.Ordinal);
        AssertSameTree(backedUpContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));

        mod.Evaluate(DELETE_ON_LOAD_SCREEN);
        WaitForWindow(COUNTDOWN);
        List<string> backupFilePaths = workspace.Repository.ListBackups(workspace.Identity).ConvertAll(static listedBackup => listedBackup.FilePath);
        mod.Evaluate($"BetterSavesWindow.instance.deleteButton:forceClick() {CLICK_YES}");
        Assert.Contains("No backups yet", WaitForWindow("The backups are in the Recycle Bin."), StringComparison.Ordinal);

        Assert.Contains(backup.FilePath, backupFilePaths);
        Assert.Equal(backupFilePaths, watcher.RecycleBin.TakenPaths);
        Assert.False(Directory.Exists(workspace.Paths.GetBackupDirectoryPath(workspace.Identity)));
        Assert.Empty(mod.ReportedProblems);

        string WaitForWindow(string expectedText) => Waiting.For(
            () =>
            {
                mod.FrontEndTick();
                string frame = mod.Evaluate("return TestUi.drawFrame()").String;
                return frame.Contains(expectedText, StringComparison.Ordinal) ? frame : null;
            },
            $"The window never said \"{expectedText}\". The watcher's log:{Environment.NewLine}{watcher.Log}");
    }

    private static TestWorkspace CreateWorkspaceWithARunningGame()
    {
        TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = GameStandIn.GetProcessName() });
        workspace.WriteSampleSave();
        return workspace;
    }

    private static void WriteFullSave(TestWorkspace workspace) =>
        GameStandIn.WriteFullSave(workspace, FULL_SAVED_FILE_NAME, [5, 5, 5]);

    /// <summary>
    /// Dispose the returned writes to let the watcher finish its backup.
    /// </summary>
    private static SaveWriterLoop MakeWatcherBusy(TestWorkspace workspace, SimulatedGame game, RunningWatcher watcher)
    {
        // The look that made the first backup may still say that it is busy.
        Waiting.Until(() => ReadBusyMark(workspace) == ModProtocol.FALSE_VALUE, $"The watcher never finished its first backup. Its log:{Environment.NewLine}{watcher.Log}");

        SaveWriterLoop writes = new(workspace, BUSY_FILE_NAME);

        try
        {
            game.Mod.RaisePostSave();
            Waiting.Until(() => ReadBusyMark(workspace) == ModProtocol.TRUE_VALUE, $"The watcher never said that it was busy. Its log:{Environment.NewLine}{watcher.Log}");
            return writes;
        }
        catch (Exception)
        {
            writes.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns null while the watcher is writing the file.
    /// </summary>
    private static string? ReadBusyMark(TestWorkspace workspace)
    {
        try
        {
            string announcementFilePath = new ModChannel(workspace.Paths.ModChannelDirectoryPath).AnnouncementFilePath;
            using FileStream announcementFile = new(announcementFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader announcementReader = new(announcementFile);

            return ModProtocol.TryParse(announcementReader.ReadToEnd(), out Dictionary<string, string> valueMap)
                ? valueMap.GetValueOrDefault(ModProtocol.BUSY_KEY)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static byte[] ReadArchivedBytes(string backupFilePath, string entryName)
    {
        using FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, BackupVerifier.ARCHIVE_READ_SHARE);
        using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);
        ZipArchiveEntry? archiveEntry = archive.GetEntry(entryName);

        Assert.NotNull(archiveEntry);

        using Stream entryStream = archiveEntry.Open();
        using MemoryStream content = new();
        entryStream.CopyTo(content);
        return content.ToArray();
    }

    private static void AssertSameTree(Dictionary<string, byte[]> expectedContentMap, Dictionary<string, byte[]> actualContentMap)
    {
        Assert.Equal(expectedContentMap.Keys.Order(StringComparer.Ordinal), actualContentMap.Keys.Order(StringComparer.Ordinal));

        foreach ((string relativePath, byte[] expectedContent) in expectedContentMap)
        {
            Assert.True(expectedContent.AsSpan().SequenceEqual(actualContentMap[relativePath]), $"{relativePath} differs.");
        }
    }

    private sealed class SaveWriterLoop : IDisposable
    {
        private static readonly TimeSpan WRITE_INTERVAL = TimeSpan.FromMilliseconds(50);

        private readonly CancellationTokenSource _stopSource = new();
        private readonly Thread _thread;

        public SaveWriterLoop(TestWorkspace workspace, string fileName)
        {
            CancellationToken stopToken = _stopSource.Token;

            _thread = new Thread(() =>
            {
                byte writeNumber = 0;

                while (!stopToken.IsCancellationRequested)
                {
                    try
                    {
                        workspace.WriteSaveFile(fileName, [writeNumber++]);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        // The watcher is reading the file, and the next write comes a moment later.
                    }

                    stopToken.WaitHandle.WaitOne(WRITE_INTERVAL);
                }
            })
            {
                IsBackground = true
            };
            _thread.Start();
        }

        public void Dispose()
        {
            _stopSource.Cancel();
            _thread.Join();
            _stopSource.Dispose();
        }
    }
}
