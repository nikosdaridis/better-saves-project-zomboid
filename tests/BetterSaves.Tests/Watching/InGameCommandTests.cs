using System.IO.Compression;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;
using BetterSaves.Tests.GameIntegration;
using static BetterSaves.Tests.TestWorkspace;

namespace BetterSaves.Tests.Watching;

public sealed class InGameCommandTests
{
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
    private static readonly TimeSpan LONG_ANSWER_WAIT = TimeSpan.FromSeconds(30);

    // A test's save has no open database, so shorter times could back it up before the mod is heard.
    private static readonly WatcherTimings PATIENT_WITH_THE_MOD = WatcherTestTimings.FAST with
    {
        ClosedSaveQuiet = LONG_ANSWER_WAIT,
        ModStartTimeout = LONG_ANSWER_WAIT
    };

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
        Assert.Equal(new ModCharacterFacts(HoursSurvived: 12, ModScriptHost.ZOMBIE_KILLS, "healthy"), row.Facts);
        Assert.Equal(ModScriptHost.GAME_DATE_TEXT, row.GameDateText);
        Assert.Equal("just now", game.Mod.DescribeAge(row.UnixMilliseconds));
        Waiting.Until(() => game.Mod.GetHealth() == PROTECTED_HEALTH, $"The mod never saw the watcher as alive and current. It says: {game.Mod.GetHealth()}.");
    }

    [Fact]
    public void TheFirstBackupOfANewGameHasItsPicture()
    {
        byte[] gamePicture = [0x89, 0x50, 0x4E, 0x47, 7, 7];

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = GameStandIn.GetProcessName() });
        Directory.Delete(workspace.SaveDirectoryPath);
        using SimulatedGame game = new(workspace);
        game.EnterMainMenu();
        using RunningWatcher watcher = new(workspace, PATIENT_WITH_THE_MOD);
        Waiting.Until(() => game.Mod.GetHealth() == PROTECTED_HEALTH, $"The mod never saw the watcher in the main menu. The watcher's log:{Environment.NewLine}{watcher.Log}");
        game.StopFrames();
        game.Mod.OnSaveGame = () =>
        {
            workspace.WriteSaveFile(BackupVerifier.SAVE_PICTURE_ENTRY_NAME, gamePicture);
            WriteFullSave(workspace);
        };
        workspace.WriteSampleSave();
        File.Delete(Path.Combine(workspace.SaveDirectoryPath, BackupVerifier.SAVE_PICTURE_ENTRY_NAME));
        game.Start();

        BackupDescriptor firstBackup = watcher.WaitForBackups(1)[^1];

        Assert.Equal(gamePicture, ReadArchivedBytes(firstBackup.FilePath, BackupVerifier.SAVE_PICTURE_ENTRY_NAME));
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
    public void AfterABiteTheBackupsFromBeforeItStayAndADeathLeadsBackToThem()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame(new BetterSavesOptions { MaxBackupCount = 2, DailyBackupCount = 0 });
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        string saveKey = workspace.Identity.ToString();
        string firstHealthyFile = WaitForNewerBackup(game, watcher, saveKey, fileBefore: null);
        string secondHealthyFile = BackUpNow(game, watcher, saveKey);

        game.Mod.IsInfected = true;
        game.Mod.BittenPartCount = 1;
        string bittenFile = BackUpNow(game, watcher, saveKey);

        // The mod sees only the infection once the wound has healed.
        game.Mod.BittenPartCount = 0;
        string healedFile = BackUpNow(game, watcher, saveKey);

        List<ModBackupRow> backups = game.Mod.GetBackups(saveKey);
        Assert.Equal([healedFile, bittenFile, secondHealthyFile, firstHealthyFile], backups.ConvertAll(static backup => backup.File));
        Assert.Equal(["bitten", "bitten", null, null], backups.ConvertAll(static backup => backup.Trouble));

        game.Mod.IsPlayerDead = true;
        game.Mod.RaisePlayerDeath();

        Assert.Equal(secondHealthyFile, game.Mod.FindBackupFileToGoBackTo(saveKey));
    }

    [Fact]
    public void BackUpNowInAPauseIsAFullSaveThoughThePauseAlreadyHadOne()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        watcher.WaitForBackups(1);
        game.Mod.IsPauseMenuOpen = true;
        watcher.WaitForBackups(2);

        Assert.True(game.Mod.BackUpNow().WasAsked);

        Waiting.Until(
            () => game.Mod.GetBackups(workspace.Identity.ToString()) is [{ Why: "manual", Completeness: "full" }, { Why: "scheduled", Completeness: "full" }, _],
            $"The backup that was asked for in the pause is not a full save. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(2, game.Mod.SaveGameCallCount);
        Assert.Equal(game.Mod.LiveSaveFrameCount, game.Mod.SavedLiveSaveParts.Count);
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

        FileStream openDatabase = GameStandIn.OpenDatabase(workspace);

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
        FileStream openDatabase = GameStandIn.OpenDatabase(workspace);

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
        FileStream openDatabase = GameStandIn.OpenDatabase(workspace);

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

        // The changed file soon gets a backup of its own, so the list may already hold two.
        Waiting.Until(
            () => game.Mod.GetBackups(saveKey).Exists(row => row.File == backup.FileName),
            "The mod never had the backup in its list in the main menu.");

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

        // The helper answers first, and its new list of backups comes a moment later.
        WaitForWindow("The backup is in place.", static frame => !frame.Contains("Game deleted", StringComparison.Ordinal));
        AssertSameTree(backedUpContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));

        mod.Evaluate(DELETE_ON_LOAD_SCREEN);
        WaitForWindow(COUNTDOWN);
        List<string> backupFilePaths = workspace.Repository.ListBackups(workspace.Identity).ConvertAll(static listedBackup => listedBackup.FilePath);
        mod.Evaluate($"BetterSavesWindow.instance.deleteButton:forceClick() {CLICK_YES}");
        WaitForWindow("The backups are in the Recycle Bin.", static frame => frame.Contains("No backups yet", StringComparison.Ordinal));

        Assert.Contains(backup.FilePath, backupFilePaths);
        Assert.Equal(backupFilePaths, watcher.RecycleBin.TakenPaths);
        Assert.False(Directory.Exists(workspace.Paths.GetBackupDirectoryPath(workspace.Identity)));
        Assert.Empty(mod.ReportedProblems);

        void WaitForWindow(string expectedText, Func<string, bool>? showsNewList = null) => Waiting.Until(
            () =>
            {
                mod.FrontEndTick();
                string frame = mod.Evaluate("return TestUi.drawFrame()").String;
                return frame.Contains(expectedText, StringComparison.Ordinal) && showsNewList?.Invoke(frame) != false;
            },
            $"The window never said \"{expectedText}\" with the list that belongs to it. The watcher's log:{Environment.NewLine}{watcher.Log}");
    }

    private static string BackUpNow(SimulatedGame game, RunningWatcher watcher, string saveKey)
    {
        string? fileBefore = game.Mod.GetBackups(saveKey) is [ModBackupRow newestBackup, ..] ? newestBackup.File : null;
        Waiting.Until(() => game.Mod.BackUpNow().WasAsked, $"The mod never took the wish for a backup. The watcher's log:{Environment.NewLine}{watcher.Log}");
        return WaitForNewerBackup(game, watcher, saveKey, fileBefore);
    }

    private static string WaitForNewerBackup(SimulatedGame game, RunningWatcher watcher, string saveKey, string? fileBefore) => Waiting.For(
        () => game.Mod.GetBackups(saveKey) is [ModBackupRow newestBackup, ..] && newestBackup.File != fileBefore ? newestBackup.File : null,
        $"The new backup never came to the top of the mod's list. The watcher's log:{Environment.NewLine}{watcher.Log}");

    private static TestWorkspace CreateWorkspaceWithARunningGame(BetterSavesOptions? options = null)
    {
        TestWorkspace workspace = new((options ?? new BetterSavesOptions()) with { GameProcessName = GameStandIn.GetProcessName() });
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
}
