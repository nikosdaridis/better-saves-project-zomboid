using System.IO.Compression;
using System.Text;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;
using BetterSaves.Tests.GameIntegration;
using BetterSaves.Watching;
using static BetterSaves.Tests.TestWorkspace;

namespace BetterSaves.Tests.Watching;

public sealed class WatcherServiceTests
{
    private const string NO_SUCH_PROCESS_NAME = "better-saves-no-such-game";
    private const string FARMING_FILE_NAME = "gos_farming.bin";
    private const string CONTENT_BEFORE_SAVE = "farming as it was at load";
    private const string CONTENT_AFTER_SAVE = "farming as it is now";

    // The mod draws this line only where the picture of Spiffo is missing.
    private const string BACKED_UP_TEXT = "Backed up";

    // The name that ModScriptHost gives its system of farms.
    private const string FARMING_SYSTEM_NAME = "farming";

    private const string LIVE_SAVE_FRAMES_LOG_TEXT = "Frames around the live save";
    private const string DIED_MEANWHILE_LOG_TEXT = "died while a backup of it was made";

    // The mod's own words for how the watcher is.
    private const string PROTECTED_HEALTH = "protected";
    private const string STOPPED_HEALTH = "stopped";

    private static readonly TimeSpan BACKUP_WAIT_TIMEOUT = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NO_BACKUP_OBSERVATION_TIME = TimeSpan.FromSeconds(2);

    // Longer than the watcher takes to ask.
    private static readonly TimeSpan HELD_FILE_TIME = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SHORT_BACKUP_INTERVAL = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan LONG_QUIET = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NEVER_IN_A_TEST = TimeSpan.FromHours(1);
    private static readonly TimeSpan SLOW_FULL_SAVE_TIME = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan FULL_SAVE_TIME = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan BACKGROUND_SAVE_DELAY = TimeSpan.FromMilliseconds(500);
    private static readonly WatcherTimings FAST_TIMINGS = WatcherTestTimings.FAST;

    [Fact]
    public void ASaveThatNoGameHasLoadedIsBackedUpAsItIs()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(BackupKind.SessionEnd, backup.Kind);
        Assert.Equal(SaveCompleteness.Closed, backup.Completeness);
        Assert.True(BackupVerifier.Verify(backup.FilePath, CancellationToken.None).IsValid);
    }

    [Fact]
    public void WithTheModTheGameIsSavedWithoutStoppingBeforeTheCopy()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        workspace.WriteSaveFile(FARMING_FILE_NAME, Encoding.UTF8.GetBytes(CONTENT_BEFORE_SAVE));
        using SimulatedGame game = new(workspace);
        game.Mod.HasSpiffoPicture = false;
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Mod.OnLiveSavePart = partName =>
        {
            if (partName == FARMING_SYSTEM_NAME)
            {
                workspace.WriteSaveFile(FARMING_FILE_NAME, Encoding.UTF8.GetBytes(CONTENT_AFTER_SAVE));
            }

            game.SaveLivePart(partName);
        };
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        BackupManifest? manifest = BackupVerifier.TryReadManifest(backup.FilePath);

        Assert.Equal(BackupKind.Scheduled, backup.Kind);
        Assert.Equal(SaveCompleteness.Live, backup.Completeness);
        Assert.Equal(0, game.Mod.SaveGameCallCount);
        Assert.Equal(game.Mod.LiveSaveFrameCount, game.Mod.SavedLiveSaveParts.Count);
        Assert.Equal(CONTENT_AFTER_SAVE, ReadArchivedText(backup.FilePath, FARMING_FILE_NAME));
        Assert.NotNull(manifest);
        Assert.Equal(SaveCompleteness.Live, manifest.Completeness);
        Assert.Equal($"{ModScriptHost.CHARACTER_FORENAME} {ModScriptHost.CHARACTER_SURNAME} (12 h, 214 kills, healthy)", manifest.Game?.CharacterName);
        Assert.Equal(ModScriptHost.GAME_VERSION, manifest.Game?.GameVersion);
        Assert.Null(manifest.Game?.FullSaveDurationMilliseconds);
        Assert.Contains($"{game.Mod.LiveSaveFrameCount} parts, one per frame", watcher.Log, StringComparison.Ordinal);

        Assert.Equal(BACKED_UP_TEXT, game.WaitForCornerText(BACKED_UP_TEXT));

        WaitUntil(
            () => watcher.Log.Contains(LIVE_SAVE_FRAMES_LOG_TEXT, StringComparison.Ordinal),
            $"The frames around the live save never reached the log. The watcher's log:{Environment.NewLine}{watcher.Log}");
    }

    [Fact]
    public void AWatcherThatStartsAgainDoesNotLogTheFramesOfALiveSaveItDidNotAskFor()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Start();
        RunAWatcherUntilItLogsTheFramesOfALiveSave(workspace);

        game.StopFrames();
        using RunningWatcher secondWatcher = new(workspace, FAST_TIMINGS);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.DoesNotContain(LIVE_SAVE_FRAMES_LOG_TEXT, secondWatcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void AWatcherThatStartsAgainDuringAPauseDoesNotLogTheFramesOfTheLiveSaveBefore()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        RunAWatcherUntilItLogsTheFramesOfALiveSave(workspace);

        // In a pause the second watcher gets a full save, which leaves the earlier live save in the mod's report.
        game.Mod.IsPausedByKey = true;
        using RunningWatcher secondWatcher = new(workspace, FAST_TIMINGS);
        secondWatcher.WaitForBackups(2);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Equal(1, game.Mod.SaveGameCallCount);
        Assert.DoesNotContain(LIVE_SAVE_FRAMES_LOG_TEXT, secondWatcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWatcherWaitsForTheGamesBackgroundSaveBeforeItCopies()
    {
        byte[] clockAfterTheLiveSave = [4, 4, 4, 4];

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        game.Mod.OnLiveSavePart = partName =>
        {
            if (partName != ModScriptHost.LIVE_SAVE_BACKGROUND_PART)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                Thread.Sleep(BACKGROUND_SAVE_DELAY);
                workspace.WriteSaveFile(GameStandIn.LIVE_SAVE_MARKER_FILE_NAME, clockAfterTheLiveSave);
            });
        };
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(SaveCompleteness.Live, backup.Completeness);
        Assert.Equal(clockAfterTheLiveSave, ReadArchivedBytes(backup.FilePath, GameStandIn.LIVE_SAVE_MARKER_FILE_NAME));
    }

    [Fact]
    public void ABiteWhileTheGameStillWritesTheLiveSaveIsWrittenDownToo()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        HoldTheLiveSaveUntilItIsReported(
            workspace,
            game,
            static mod =>
            {
                mod.HasInjury = true;
                mod.BittenPartCount = 1;
                mod.IsInfected = true;
            },
            static report => report.Game.Infection is not null);
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        GameSnapshotInfo? recordedGame = BackupVerifier.TryReadManifest(backup.FilePath)?.Game;
        Assert.Equal(SaveCompleteness.Live, backup.Completeness);
        Assert.Equal(CharacterInfection.Bite, recordedGame?.Infection);
        Assert.EndsWith(", a little hurt)", recordedGame?.CharacterName, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeathWhileTheGameStillWritesTheLiveSaveLeavesNoBackupUntilTheNextCharacterIsAlive()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        HoldTheLiveSaveUntilItIsReported(workspace, game, static mod => mod.IsPlayerDead = true, static report => report.PlayerState == PlayerState.Dead);
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        WaitUntilTheBackupOfADeathIsDropped(watcher);

        Assert.Empty(workspace.Repository.ListBackups(workspace.Identity));

        game.Mod.OnLiveSavePart = game.SaveLivePart;
        game.Mod.IsPlayerDead = false;
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(BackupKind.Scheduled, backup.Kind);
        Assert.Equal(PlayerState.Alive, BackupVerifier.TryReadManifest(backup.FilePath)?.Game?.PlayerState);
    }

    [Fact]
    public void ADeathDuringTheCopyLeavesNoScheduledBackup()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Start();

        using RunningWatcher watcher = StartWatcherAndDieDuringItsCopy(workspace, game);
        WaitUntilTheBackupOfADeathIsDropped(watcher);

        Assert.Empty(Directory.EnumerateFiles(workspace.Paths.GetBackupDirectoryPath(workspace.Identity)));
    }

    [Fact]
    public void ADeathInAnotherSaveDuringTheCopySaysNothingAboutTheBackup()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Start();

        using RunningWatcher watcher = StartWatcherAndDieDuringItsCopy(workspace, game, saveNameByThen: "AnotherSave");
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(PlayerState.Alive, BackupVerifier.TryReadManifest(backup.FilePath)?.Game?.PlayerState);
    }

    [Fact]
    public void ABackupThatThePlayerAskedForSaysThatTheCharacterDiedMeanwhile()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.WaitForBackups(1);
        GameStandIn.AgeTheClockFile(workspace);
        HoldTheLiveSaveUntilItIsReported(workspace, game, static mod => mod.IsPlayerDead = true, static report => report.PlayerState == PlayerState.Dead);

        Assert.True(game.Mod.BackUpNow().WasAsked);
        BackupDescriptor backup = watcher.WaitForBackups(2).Single(static backup => backup.Kind == BackupKind.Manual);

        GameSnapshotInfo? recordedGame = BackupVerifier.TryReadManifest(backup.FilePath)?.Game;
        Assert.Equal(SaveCompleteness.Live, backup.Completeness);
        Assert.Equal(PlayerState.Dead, recordedGame?.PlayerState);
        Assert.EndsWith(", dead)", recordedGame?.CharacterName, StringComparison.Ordinal);
    }

    [Fact]
    public void ALiveSaveWhoseBackgroundSaveNeverRanIsNotLabelledLive()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);

        game.Mod.OnLiveSavePart = null;
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { LiveSaveProofTimeout = WatcherTestTimings.SHORT_MOD_WAIT });

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(SaveCompleteness.HotSave, backup.Completeness);
        Assert.Equal(game.Mod.LiveSaveFrameCount, game.Mod.SavedLiveSaveParts.Count);
        Assert.Contains($"did not write {GameStandIn.LIVE_SAVE_MARKER_FILE_NAME}", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void ASleepingCharacterGetsTheGamesFullSaveBeforeTheCopy()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        workspace.WriteSaveFile(FARMING_FILE_NAME, Encoding.UTF8.GetBytes(CONTENT_BEFORE_SAVE));
        using SimulatedGame game = new(workspace);
        game.Mod.HasSpiffoPicture = false;
        game.Mod.IsPlayerAsleep = true;
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        BackupManifest? manifest = BackupVerifier.TryReadManifest(backup.FilePath);

        Assert.Equal(SaveCompleteness.FullSave, backup.Completeness);
        Assert.Equal(1, game.Mod.SaveGameCallCount);
        Assert.Empty(game.Mod.SavedLiveSaveParts);
        Assert.Equal(CONTENT_AFTER_SAVE, ReadArchivedText(backup.FilePath, FARMING_FILE_NAME));
        Assert.NotNull(manifest);
        Assert.Equal(SaveCompleteness.FullSave, manifest.Completeness);
        Assert.Equal(BACKED_UP_TEXT, game.WaitForCornerText(BACKED_UP_TEXT));
    }

    [Fact]
    public void APausedGameGetsItsFullSaveAndABackupLongBeforeTheBackupIsDue()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () =>
        {
            Thread.Sleep(FULL_SAVE_TIME);
            WriteFullSave(workspace);
        };
        game.Start();

        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor firstBackup = watcher.WaitForBackups(1)[0];

        workspace.WriteSaveFile("map_meta.bin", [7, 7, 7]);
        game.Mod.IsPausedByKey = true;
        BackupDescriptor secondBackup = watcher.WaitForBackups(2).Single(backup => backup.FilePath != firstBackup.FilePath);

        Assert.Equal(SaveCompleteness.Live, firstBackup.Completeness);
        Assert.Equal(SaveCompleteness.FullSave, secondBackup.Completeness);
        Assert.Equal(BackupKind.Scheduled, secondBackup.Kind);
        Assert.Equal(1, game.Mod.SaveGameCallCount);
        Assert.Contains("the mod is asked for the game's full save now", watcher.Log, StringComparison.Ordinal);
        Assert.Contains("it held the game still for", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void OnAGameThatGivesTheModStorageOfItsOwnTheBackupsKnowTheGameAndAPauseStillGetsTheFullSave()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace, hasModStorage: true);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();

        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor firstBackup = watcher.WaitForBackups(1)[0];
        game.Mod.IsPausedByKey = true;
        BackupDescriptor secondBackup = watcher.WaitForBackups(2).Single(backup => backup.FilePath != firstBackup.FilePath);

        Assert.True(File.Exists(Path.Combine(workspace.Paths.ModStorageChannelDirectoryPath, ModProtocol.MOD_FILE_NAME)));
        Assert.False(File.Exists(Path.Combine(workspace.Paths.ModChannelDirectoryPath, ModProtocol.MOD_FILE_NAME)));
        Assert.Equal(SaveCompleteness.Live, firstBackup.Completeness);
        Assert.Equal(ModScriptHost.GAME_DATE_TEXT, BackupVerifier.TryReadManifest(firstBackup.FilePath)?.Game?.GameDateText);
        Assert.Equal(SaveCompleteness.FullSave, secondBackup.Completeness);
        Assert.Equal(1, game.Mod.SaveGameCallCount);
    }

    [Fact]
    public void APauseRightAfterABackupGetsTheFullSaveThoughThePausedGameWritesNothing()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();

        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor firstBackup = watcher.WaitForBackups(1)[0];

        game.Mod.IsPausedByKey = true;
        BackupDescriptor secondBackup = watcher.WaitForBackups(2).Single(backup => backup.FilePath != firstBackup.FilePath);

        Assert.Equal(SaveCompleteness.Live, firstBackup.Completeness);
        Assert.Equal(SaveCompleteness.FullSave, secondBackup.Completeness);
        Assert.Equal(1, game.Mod.SaveGameCallCount);
    }

    [Fact]
    public void BehindTheWorldMapNoBackupIsMadeAndTheNextOneIsALiveSave()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        game.Mod.IsWorldMapOpen = true;
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        // The mod may be asked once before it has said that the game is paused.
        Assert.InRange(game.Mod.SavedLiveSaveParts.Count, 0, game.Mod.LiveSaveFrameCount);
        Assert.Empty(workspace.Repository.ListBackups(workspace.Identity));

        game.Mod.IsWorldMapOpen = false;

        Assert.Equal(SaveCompleteness.Live, watcher.WaitForBackups(1)[0].Completeness);
    }

    [Fact]
    public void ARequestIsWrittenAgainWhenAnotherProgramHeldTheFile()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        game.Start();
        using RunningWatcher watcher = StartWatcherWhileItsFileIsHeld(workspace);

        Assert.Equal(SaveCompleteness.Live, watcher.WaitForBackups(1)[0].Completeness);
    }

    [Fact]
    public void ALiveSaveThatAPauseCutsShortBecomesTheFullSaveOfThatPause()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        GameStandIn.AgeTheClockFile(workspace);
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Mod.OnLiveSavePart = partName =>
        {
            game.SaveLivePart(partName);
            game.Mod.IsPausedByKey |= partName == ModScriptHost.LIVE_SAVE_BACKGROUND_PART;
        };
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { LiveSaveProofTimeout = NEVER_IN_A_TEST });

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(SaveCompleteness.FullSave, backup.Completeness);
        Assert.Equal(1, game.Mod.SaveGameCallCount);
        Assert.Contains("The game was paused before it had finished the live save", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void ASaveThatIsStillLoadingIsNotCopiedUntilTheModReports()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        using FileStream openDatabase = GameStandIn.OpenDatabase(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { ModStartTimeout = SHORT_BACKUP_INTERVAL });

        // Far longer than the timeout, which counts only the time that the game goes on writing.
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Empty(workspace.Repository.ListBackups(workspace.Identity));

        game.Start();

        Assert.Equal(SaveCompleteness.Live, watcher.WaitForBackups(1)[0].Completeness);
    }

    [Fact]
    public void ASaveThatTheGameGoesOnWritingWithoutTheModIsCopiedWithoutIt()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using FileStream openDatabase = GameStandIn.OpenDatabase(workspace);
        using SaveWriterLoop writes = new(workspace, FARMING_FILE_NAME, SHORT_BACKUP_INTERVAL);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { ModStartTimeout = SHORT_BACKUP_INTERVAL });

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(BackupKind.Scheduled, backup.Kind);
        Assert.Equal(SaveCompleteness.HotSave, backup.Completeness);
    }

    [Fact]
    public void ACopyWithoutTheModIsDroppedWhenTheModReportsWhileTheSaveSettles()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        using SimulatedGame game = new(workspace);
        workspace.WriteSampleSave();
        using FileStream openDatabase = GameStandIn.OpenDatabase(workspace);
        SaveWriterLoop writes = new(workspace, FARMING_FILE_NAME);

        // On a busy machine the writes can be far apart, and the save must not seem quiet between them.
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { QuietBeforeCapture = LONG_QUIET, QuietWaitTimeout = NEVER_IN_A_TEST });
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        using (writes)
        {
            WaitUntil(
                () => TryReadChannelFile(channel.AnnouncementFilePath) is { } valueMap && IsBusy(valueMap),
                $"The watcher never waited for a quiet moment to copy the save. Its log:{Environment.NewLine}{watcher.Log}");

            game.Start();
        }

        Assert.Equal(SaveCompleteness.Live, watcher.WaitForBackups(1)[0].Completeness);
    }

    [Fact]
    public void AFullSaveThatLeftNoTraceOnDiskIsNotLabelledFull()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.IsPlayerAsleep = true;
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(1, game.Mod.SaveGameCallCount);
        Assert.Equal(SaveCompleteness.HotSave, backup.Completeness);
    }

    [Fact]
    public void AModThatStopsAnsweringDoesNotStopTheBackups()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);

        // The mod reports once as the save loads, and no frame ever runs after it.
        game.Mod.StartGame();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { SaveAnswerTimeout = WatcherTestTimings.SHORT_MOD_WAIT });

        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(0, game.Mod.SaveGameCallCount);
        Assert.Equal(BackupKind.Scheduled, backup.Kind);
        Assert.Equal(SaveCompleteness.HotSave, backup.Completeness);
    }

    [Fact]
    public void TheSaveOfAPlayerWhoLeftIsBackedUpWithoutAskingTheMod()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Start();
        BackupDescriptor firstBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.Live, null, CancellationToken.None);

        WriteFullSave(workspace);
        game.Mod.RaisePostSave();
        game.EnterMainMenu();

        // With a backup every 30 seconds the next one is due before the spacing for the game's own saves has passed.
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { MinimumBackupSpacing = NEVER_IN_A_TEST, BackupIntervalOverride = SHORT_BACKUP_INTERVAL });
        BackupDescriptor lastBackup = watcher.WaitForBackups(2).Single(backup => backup.FilePath != firstBackup.FilePath);

        Assert.Equal(BackupKind.GameSave, lastBackup.Kind);
        Assert.Equal(SaveCompleteness.FullSave, lastBackup.Completeness);
        Assert.DoesNotContain("did not answer", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSaveOfAPlayerWhoLeavesEndsTheWaitForTheMod()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);

        // No frame ever runs, as for a player who leaves before the mod has seen the request.
        game.Mod.StartGame();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { SaveAnswerTimeout = NEVER_IN_A_TEST });
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        WaitUntil(
            () => TryReadChannelFile(channel.AnnouncementFilePath) is { } valueMap && ModProtocol.ReadLong(valueMap, ModProtocol.REQUEST_ID_KEY) > 0,
            "The watcher never asked the mod for a save.");

        WriteFullSave(workspace);
        game.Mod.RaisePostSave();
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(0, game.Mod.SaveGameCallCount);
        Assert.Equal(SaveCompleteness.FullSave, backup.Completeness);
    }

    [Fact]
    public void ASaveTheGameMadeBeforeTheRequestDoesNotAnswerIt()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Start();
        WriteFullSave(workspace);
        game.Mod.RaisePostSave();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { BackupIntervalOverride = SHORT_BACKUP_INTERVAL });
        BackupDescriptor firstBackup = watcher.WaitForBackups(1)[0];

        workspace.WriteSaveFile("map_meta.bin", [7, 7, 7]);
        BackupDescriptor secondBackup = watcher.WaitForBackups(2).Single(backup => backup.FilePath != firstBackup.FilePath);

        Assert.Equal(BackupKind.GameSave, firstBackup.Kind);
        Assert.Equal(SaveCompleteness.Live, secondBackup.Completeness);
    }

    [Fact]
    public void ASaveDeletedBeforeItWasCopiedCountsAsNoFailedBackup()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnLiveSavePart = partName =>
        {
            if (partName == ModScriptHost.LIVE_SAVE_BACKGROUND_PART)
            {
                Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
            }
        };
        game.Start();
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        long commandId = WriteCommand(channel, ModProtocol.BACKUP_NOW_COMMAND, workspace.Identity);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { LiveSaveProofTimeout = WatcherTestTimings.SHORT_MOD_WAIT });

        AnnouncedCommand answer = WaitForAnswer(channel, commandId, ModCommandState.Failed, watcher);

        Assert.Equal("This save is gone, so no backup was made.", answer.Text);
        Assert.DoesNotContain("ERROR", watcher.Log, StringComparison.Ordinal);
        Assert.NotEqual(ModProtocol.WARNING_NOTICE_KIND, ReadChannelFile(channel.AnnouncementFilePath).GetValueOrDefault(ModProtocol.NOTICE_KIND_KEY));
    }

    [Fact]
    public void ADeadCharacterGetsNoScheduledBackupButAManualOne()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.IsPlayerDead = true;
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Empty(workspace.Repository.ListBackups(workspace.Identity));

        Assert.True(game.Mod.BackUpNow().WasAsked);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        Assert.Equal(BackupKind.Manual, backup.Kind);
        Assert.Equal(SaveCompleteness.HotSave, backup.Completeness);
        Assert.Equal(0, game.Mod.SaveGameCallCount);
        Assert.Empty(game.Mod.SavedLiveSaveParts);
    }

    [Fact]
    public void EveryBackupFollowsALiveSaveAndNoneStopsTheGame()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { BackupIntervalOverride = SHORT_BACKUP_INTERVAL });
        BackupDescriptor firstBackup = watcher.WaitForBackups(1)[0];

        // Any write will do, since a save without changes gets no scheduled backup.
        workspace.WriteSaveFile("map_meta.bin", [7, 7, 7]);
        BackupDescriptor secondBackup = watcher.WaitForBackups(2).Single(backup => backup.FilePath != firstBackup.FilePath);

        Assert.Equal(SaveCompleteness.Live, firstBackup.Completeness);
        Assert.Equal(SaveCompleteness.Live, secondBackup.Completeness);
        Assert.Equal(BackupKind.Scheduled, secondBackup.Kind);
        Assert.Equal(0, game.Mod.SaveGameCallCount);
    }

    [Fact]
    public void ASettingChangedInTheGameIsWrittenIntoTheSettingsFileAndConfirmedInTheGame()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Mod.BuildOptionsScreen();
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS, usesSettingsFile: true);
        watcher.WaitForBackups(1);

        game.Mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        game.Mod.SetTickBox(ModProtocol.DELETE_BACKUPS_OF_DELETED_GAMES_KEY, false);
        game.Mod.PressApply();

        BetterSavesOptions savedOptions = WaitFor(
            () => TryReadSettingsFile(workspace) is { MaxBackupCount: 40 } changedOptions ? changedOptions : null,
            $"The change made in the game never reached the settings file. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.False(savedOptions.DeleteBackupsOfDeletedGames);
        Assert.True(savedOptions.ModSettingsRevision > 0);

        Assert.Equal(workspace.Options.ZomboidUserPath, savedOptions.ZomboidUserPath);
        Assert.Equal(workspace.Options.GameProcessName, savedOptions.GameProcessName);
        Assert.Equal(workspace.Options.BackupIntervalSeconds, savedOptions.BackupIntervalSeconds);

        Assert.Contains("keeping 40", game.WaitForDrawnText("settings saved"), StringComparison.Ordinal);
        Assert.Equal(40, game.Mod.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY).OptionValue);

        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        WaitUntil(() => channel.TryReadSettingsChange() is { HasSettings: false }, "The mod never cleared the change the watcher had taken.");
    }

    [Fact]
    public void TheStartWithWindowsIsSwitchedInTheGameAndTheGameShowsHowItIs()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        StartupSwitchStandIn startupSwitch = new();
        using SimulatedGame game = StartGameWithOptionsPage(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS, usesSettingsFile: true, startupSwitch: startupSwitch);
        watcher.WaitForBackups(1);

        game.Mod.SetTickBox(ModProtocol.START_WITH_WINDOWS_KEY, false);
        game.Mod.PressApply();

        WaitUntil(() => startupSwitch.IsOn == false, $"The start with Windows was never switched off. The watcher's log:{Environment.NewLine}{watcher.Log}");
        game.WaitForDrawnText("settings saved");
        Assert.Equal(new TickBoxReading(false, false), game.Mod.ReadTickBox(ModProtocol.START_WITH_WINDOWS_KEY));

        // As Task Manager does it.
        startupSwitch.Turn(isOn: true);

        WaitUntil(
            () => game.Mod.ReadTickBox(ModProtocol.START_WITH_WINDOWS_KEY) == new TickBoxReading(true, true),
            $"The options page never showed what was switched outside the game. The watcher's log:{Environment.NewLine}{watcher.Log}");
    }

    [Fact]
    public void AStartWithWindowsThatCannotBeChangedIsSaidInTheGameAndTheOptionsPageGoesBackToHowItIs()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        StartupSwitchStandIn startupSwitch = new() { IsBroken = true };
        using SimulatedGame game = StartGameWithOptionsPage(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS, usesSettingsFile: true, startupSwitch: startupSwitch);
        watcher.WaitForBackups(1);

        game.Mod.SetTickBox(ModProtocol.START_WITH_WINDOWS_KEY, false);
        game.Mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        game.Mod.PressApply();

        game.WaitForDrawnText("could not change its start with Windows");
        Assert.Equal(new TickBoxReading(true, true), game.Mod.ReadTickBox(ModProtocol.START_WITH_WINDOWS_KEY));
        Assert.Equal(40, TryReadSettingsFile(workspace)?.MaxBackupCount);
    }

    [Fact]
    public void AnEditOfTheSettingsFileShowsUpOnTheOptionsPageOfTheGame()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Mod.BuildOptionsScreen();
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS, usesSettingsFile: true);
        watcher.WaitForBackups(1);

        SettingsFile.Save(workspace, workspace.Options with { BackupIntervalSeconds = 70, ShowInGameNotices = false });

        WaitUntil(
            () => game.Mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY) is { OptionValue: 70, LabelText: "70" },
            $"The options page never showed the edited settings file. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(new TickBoxReading(false, false), game.Mod.ReadTickBox(ModProtocol.SHOW_NOTICES_KEY));
    }

    [Fact]
    public void ASettingsFileThatIsBrokenIsNotReplacedByAChangeFromTheGame()
    {
        const string BROKEN_SETTINGS_TEXT = "{ \"backupIntervalSeconds\": ";

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Mod.BuildOptionsScreen();
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS, usesSettingsFile: true);
        watcher.WaitForBackups(1);
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);

        File.WriteAllText(configurationFilePath, BROKEN_SETTINGS_TEXT);
        game.Mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        game.Mod.PressApply();

        WaitUntil(
            () => WatcherStatusStore.TryRead(workspace.Paths.StatusFilePath) is { LastError: string lastError } && lastError.Contains("could not be saved", StringComparison.Ordinal),
            $"The watcher never said that it could not save the change. Its log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(BROKEN_SETTINGS_TEXT, File.ReadAllText(configurationFilePath));

        SettingsFile.Save(workspace, workspace.Options with { DailyBackupCount = 4 });
        BetterSavesOptions savedOptions = WaitFor(
            () => TryReadSettingsFile(workspace) is { MaxBackupCount: 40 } changedOptions ? changedOptions : null,
            $"The change made in the game was not taken after the settings file was repaired. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(4, savedOptions.DailyBackupCount);
    }

    [Fact]
    public void TheSettingsFileSaysHowLongTheLogIsKept()
    {
        const int KEPT_DAYS = 30;

        using TestWorkspace workspace = new();
        BetterSavesOptionsStore.Save(
            BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath),
            workspace.Options with { LogRetentionDays = KEPT_DAYS });
        RecentLog log = new(NullLog.Instance, TimeProvider.System, workspace.RootPath, Environment.UserName);
        using WatcherService watcherService = new(workspace.HomePath, FAST_TIMINGS, TimeProvider.System, log);

        Assert.Equal(KEPT_DAYS, watcherService.LogRetentionDays);
    }

    [Fact]
    public void AnErrorThatEndsTheWatcherBeforeItsFirstPassReachesTheGame()
    {
        using TestWorkspace workspace = new();
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        Directory.CreateDirectory(channel.DirectoryPath);
        RecentLog log = new(NullLog.Instance, TimeProvider.System, workspace.RootPath, Environment.UserName);

        using (new WatcherService(workspace.HomePath, FAST_TIMINGS, TimeProvider.System, log, workspace.Options))
        {
            // Never run.
        }

        log.Error("The watcher ended because of an error.");

        Assert.EndsWith("ERROR The watcher ended because of an error.", Assert.Single(channel.TryReadRecentLines()?.Problems ?? []), StringComparison.Ordinal);
    }

    [Fact]
    public void OnceTheGameHasMadeItsFolderItGetsTheLinesFromBefore()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        // Without a save the watcher logs nothing after its start.
        Directory.Delete(workspace.SaveDirectoryPath);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        WaitUntil(() => File.Exists(workspace.Paths.StatusFilePath), "The watcher never wrote its status.");
        Assert.False(Directory.Exists(channel.DirectoryPath));

        Directory.CreateDirectory(Path.GetDirectoryName(channel.DirectoryPath) ?? channel.DirectoryPath);

        RecentLines recentLines = Waiting.For(channel.TryReadRecentLines, "The game never got the watcher's lines.");
        Assert.Contains("INFO  Watcher started. Home %USERPROFILE%", Assert.Single(recentLines.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public void APassThatFailsDoesNotBringOnTheNextOneByLoggingItsError()
    {
        const string FAILED_PASS_LOG_TEXT = "One pass of the watcher failed.";
        const int EXPECTED_PASS_COUNT = 3;
        const int LATE_PASS_COUNT = 1;
        TimeSpan betweenPasses = TimeSpan.FromSeconds(1);

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        Directory.CreateDirectory(workspace.Paths.ModChannelDirectoryPath);
        Directory.CreateDirectory(workspace.Paths.ModStorageRootPath);

        // A file where every pass wants to make a folder.
        File.WriteAllBytes(Path.GetDirectoryName(workspace.Paths.ModStorageChannelDirectoryPath) ?? workspace.RootPath, []);

        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { ActiveTick = betweenPasses });
        Thread.Sleep(betweenPasses * (EXPECTED_PASS_COUNT - 0.5));

        int failedPassCount = watcher.Log.Split(FAILED_PASS_LOG_TEXT).Length - 1;
        Assert.InRange(failedPassCount, 1, EXPECTED_PASS_COUNT + LATE_PASS_COUNT);
    }

    [Fact]
    public void ASaveCanBeRestoredWhileTheWatcherRuns()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        workspace.WriteSaveFile("map_t.bin", [9, 9, 9]);

        RestoreResult result = new SaveRestorer(workspace.Paths, workspace.Repository, NullLog.Instance).Restore(backup, CancellationToken.None);

        Assert.NotNull(result.SafetyBackup);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AGoBackThatAnotherProgramDidNotFinishIsFinishedByTheRunningWatcher()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        // Nothing wakes the loop when a program ends, so it must stay awake by itself.
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { IdleTick = NEVER_IN_A_TEST });
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        workspace.WriteSaveFile("map_t.bin", [9, 9, 9]);
        watcher.WaitForBackups(2);

        StagedRestore cutOffRestore = workspace.CutOffRestore(backup);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        // The other program still runs, so the restore is its own to finish.
        Assert.False(Directory.Exists(workspace.SaveDirectoryPath));

        using (File.OpenRead(Path.Combine(cutOffRestore.PreviousDirectoryPath, "players.db")))
        {
            cutOffRestore.Release();
            WaitUntil(() => watcher.Log.Contains("could not be finished", StringComparison.Ordinal), "The watcher never tried to finish the go-back.");
        }

        WaitUntil(() => Directory.Exists(workspace.SaveDirectoryPath), "The save that the other program left behind never came back.");

        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void TheListOfBackupsIsWrittenForTheGameAndItsNumberAnnounced()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        Dictionary<string, string> listValueMap = WaitFor(
            () => TryReadChannelFile(channel.BackupListFilePath) is { } valueMap && valueMap.GetValueOrDefault(ModProtocol.BACKUP_COUNT_KEY) == "1" ? valueMap : null,
            $"The list of backups never named the backup. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(workspace.Identity.ToString(), listValueMap["1.save"]);
        Assert.Equal(backup.FileName, listValueMap["1.file"]);
        Assert.Equal("sessionend", listValueMap["1.why"]);
        Assert.Equal("closed", listValueMap["1.completeness"]);
        Assert.Equal(backup.SizeBytes.ToString(), listValueMap["1.sizeBytes"]);

        WaitUntil(
            () => TryReadChannelFile(channel.AnnouncementFilePath)?.GetValueOrDefault(ModProtocol.BACKUPS_REVISION_KEY) == listValueMap[ModProtocol.REVISION_KEY],
            "The watcher never announced the number of the list it wrote.");
    }

    [Fact]
    public void TheGamesPictureOfABackupIsPutWhereTheGameCanLoadItAndNamedInTheList()
    {
        byte[] gamePicture = [0x89, 0x50, 0x4E, 0x47, 9, 9];

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        workspace.WriteSaveFile("thumb.png", gamePicture);
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.WaitForBackups(1);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        Dictionary<string, string> listValueMap = WaitFor(
            () => TryReadChannelFile(channel.BackupListFilePath) is { } valueMap && valueMap.GetValueOrDefault("1.picture", string.Empty).Length > 0 ? valueMap : null,
            $"The list of backups never named the picture of the backup. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(gamePicture, File.ReadAllBytes(Path.Combine(channel.DirectoryPath, BackupPictureStore.DIRECTORY_NAME, listValueMap["1.picture"])));
        Assert.True(long.Parse(listValueMap["1.pictureUnixMs"], System.Globalization.CultureInfo.InvariantCulture) > 0);
    }

    [Fact]
    public void ABackupAskedForInTheGameIsMadeAndAnswered()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.WaitForBackups(1);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        long commandId = WriteCommand(channel, ModProtocol.BACKUP_NOW_COMMAND, workspace.Identity);

        WaitForAnswer(channel, commandId, ModCommandState.Done, watcher);
        Assert.Contains(workspace.Repository.ListBackups(workspace.Identity), static backup => backup.Kind == BackupKind.Manual);
    }

    [Fact]
    public void ARestoreAskedForInTheGameWaitsUntilTheGameLetsGoOfTheSave()
    {
        const string CHANGED_FILE_NAME = "map_t.bin";
        byte[] contentWrittenAfterTheBackup = [9, 9, 9];

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        long commandId;

        using (FileStream openDatabase = GameStandIn.OpenDatabase(workspace))
        {
            string changedFilePath = workspace.WriteSaveFile(CHANGED_FILE_NAME, contentWrittenAfterTheBackup);
            commandId = WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, backup.FileName);

            WaitForAnswer(channel, commandId, ModCommandState.Ready, watcher);
            Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

            Assert.Equal(contentWrittenAfterTheBackup, File.ReadAllBytes(changedFilePath));
            Assert.Equal(ModCommandState.Ready, channel.TryReadAnnouncedCommand()?.State);
        }

        WaitForAnswer(channel, commandId, ModCommandState.Done, watcher);
        AssertSameTree(originalContentMap, TestWorkspace.ReadTree(workspace.SaveDirectoryPath));

        BackupDescriptor safetyBackup = WaitFor(
            () => workspace.Repository.ListBackups(workspace.Identity).Find(static candidate => candidate.Kind == BackupKind.PreRestore),
            $"The save that was replaced was never packed into a safety backup. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.Equal(contentWrittenAfterTheBackup, ReadArchivedBytes(safetyBackup.FilePath, CHANGED_FILE_NAME));
        WaitUntil(() => !Directory.Exists(workspace.Paths.RestoreStagingRootPath), "The restore left its staging folder in the game's folder.");

        // Only the first backup and the safety backup, since the restored save holds no change.
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Equal(2, workspace.Repository.ListBackups(workspace.Identity).Count);
    }

    [Fact]
    public void ARestoreOfABackupThatIsGoneIsRefusedWithAReason()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.WaitForBackups(1);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        long commandId = WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, "2020-01-01_00-00-00_scheduled_full.zip");
        AnnouncedCommand answer = WaitForAnswer(channel, commandId, ModCommandState.Failed, watcher);

        Assert.Contains("no longer exists", answer.Text, StringComparison.Ordinal);
        Assert.Equal(originalContentMap.Count, TestWorkspace.ReadTree(workspace.SaveDirectoryPath).Count);
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void TheBackupsOfAGameDeletedInTheGameAreCountedDownInTheListAndThenDeleted()
    {
        TimeSpan shortLifetime = TimeSpan.FromSeconds(3);

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { DeletedGameBackupLifetime = shortLifetime, DeletedGameCheckInterval = SHORT_BACKUP_INTERVAL });
        watcher.WaitForBackups(1);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
        WriteDeletedSave(channel, workspace.Identity);

        long deletionUnixMilliseconds = WaitForDeletionTime(channel, static unixMilliseconds => unixMilliseconds > 0, watcher);

        WaitUntil(
            () => workspace.Repository.ListBackups(workspace.Identity).Count == 0,
            $"The backups of the deleted game were never deleted. The watcher's log:{Environment.NewLine}{watcher.Log}");

        Assert.True(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= deletionUnixMilliseconds, "The backups were deleted before the moment that the list had named.");
        WaitUntil(() => IsBackupListEmpty(channel), "The list still named the backups that were deleted.");
        Assert.Empty(watcher.RecycleBin.TakenPaths);
    }

    [Fact]
    public void DeleteNowInTheGameIsCarriedOutOnlyForAGameThatIsGone()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { BackupListRefreshInterval = NEVER_IN_A_TEST });
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        long refusedCommandId = WriteCommand(channel, ModProtocol.DELETE_BACKUPS_COMMAND, workspace.Identity);
        AnnouncedCommand refusal = WaitForAnswer(channel, refusedCommandId, ModCommandState.Failed, watcher);

        Assert.Equal("This save is still there. Its backups were not deleted.", refusal.Text);
        Assert.True(File.Exists(backup.FilePath));

        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
        long commandId = WriteCommand(channel, ModProtocol.DELETE_BACKUPS_COMMAND, workspace.Identity);
        WaitForAnswer(channel, commandId, ModCommandState.Done, watcher);

        Assert.Equal([backup.FilePath], watcher.RecycleBin.TakenPaths);
        Assert.False(Directory.Exists(workspace.Paths.GetBackupDirectoryPath(workspace.Identity)));
        WaitUntil(() => IsBackupListEmpty(channel), "The list still named the backups that were deleted.");

        long lateCommandId = WriteCommand(channel, ModProtocol.DELETE_BACKUPS_COMMAND, workspace.Identity);

        Assert.Equal("These backups no longer exist.", WaitForAnswer(channel, lateCommandId, ModCommandState.Failed, watcher).Text);
    }

    [Theory]
    [InlineData(0, "Windows cannot move these backups to the Recycle Bin. Use Open folder and delete them there.")]
    [InlineData(1, "Some of the backups could not be deleted. Try again.")]
    public void DeleteNowSaysWhatTheRecycleBinDidNotTake(int binCapacity, string expectedText)
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.RecycleBin.Capacity = binCapacity;
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        long commandId = WriteCommand(channel, ModProtocol.DELETE_BACKUPS_COMMAND, workspace.Identity);

        Assert.Equal(expectedText, WaitForAnswer(channel, commandId, ModCommandState.Failed, watcher).Text);
        Assert.Equal(2 - binCapacity, workspace.Repository.ListBackups(workspace.Identity).Count);
    }

    [Fact]
    public void TurningTheDeletionOffAndOnStopsTheCountdownAndStartsItAnewAtOnce()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { DeletedGameCheckInterval = NEVER_IN_A_TEST, BackupListRefreshInterval = NEVER_IN_A_TEST }, usesSettingsFile: true);
        watcher.WaitForBackups(1);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
        WriteDeletedSave(channel, workspace.Identity);
        long firstDeletionUnixMilliseconds = WaitForDeletionTime(channel, static unixMilliseconds => unixMilliseconds > 0, watcher);

        SettingsFile.Save(workspace, workspace.Options with { DeleteBackupsOfDeletedGames = false });
        WaitForDeletionTime(channel, static unixMilliseconds => unixMilliseconds == 0, watcher);

        SettingsFile.Save(workspace, workspace.Options);
        WaitForDeletionTime(channel, unixMilliseconds => unixMilliseconds > firstDeletionUnixMilliseconds, watcher);

        Assert.Single(workspace.Repository.ListBackups(workspace.Identity));
    }

    [Fact]
    public void AGoneGameIsBroughtBackThoughAnotherOneOfItsNameIsThere()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        SaveIdentity otherIdentity = new("Survivor", workspace.Identity.SaveName);
        string otherSaveDirectoryPath = workspace.Paths.GetSaveDirectoryPath(otherIdentity);
        Directory.CreateDirectory(Path.GetDirectoryName(otherSaveDirectoryPath) ?? otherSaveDirectoryPath);
        Directory.Move(workspace.SaveDirectoryPath, otherSaveDirectoryPath);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        WaitUntil(
            () => workspace.Repository.ListBackups(otherIdentity).Count > 0,
            $"The other game was never backed up. The watcher's log:{Environment.NewLine}{watcher.Log}");
        WriteDeletedSave(channel, workspace.Identity);
        WaitForDeletionTime(channel, static unixMilliseconds => unixMilliseconds > 0, watcher);

        long commandId = WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, backup.FileName);
        WaitForAnswer(channel, commandId, ModCommandState.Done, watcher);

        WaitUntil(
            () => !File.Exists(Path.Combine(workspace.Paths.GetBackupDirectoryPath(workspace.Identity), GoneSaveBackups.MARK_FILE_NAME)),
            $"The game that is back still counted as deleted. The watcher's log:{Environment.NewLine}{watcher.Log}");
        Assert.Equal(TestWorkspace.ReadTree(otherSaveDirectoryPath).Keys.Order(StringComparer.Ordinal), TestWorkspace.ReadTree(workspace.SaveDirectoryPath).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ARestoreTheGameGaveUpOnBeforeTheWatcherTookItIsNotCarriedOut()
    {
        const string CHANGED_FILE_NAME = "map_t.bin";
        byte[] contentWrittenAfterTheBackup = [9, 9, 9];

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        string changedFilePath = workspace.WriteSaveFile(CHANGED_FILE_NAME, contentWrittenAfterTheBackup);

        long commandId = WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, backup.FileName, isHandledByMod: true);
        AnnouncedCommand answer = WaitForAnswer(channel, commandId, ModCommandState.Failed, watcher);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Contains("Nothing was changed", answer.Text, StringComparison.Ordinal);
        Assert.Equal(contentWrittenAfterTheBackup, File.ReadAllBytes(changedFilePath));
        Assert.DoesNotContain(workspace.Repository.ListBackups(workspace.Identity), static candidate => candidate.Kind == BackupKind.PreRestore);
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void ARestoreTheGameGaveUpOnWhileItWaitedForTheSaveIsNotPutInPlace()
    {
        const string CHANGED_FILE_NAME = "map_t.bin";
        byte[] contentWrittenAfterTheBackup = [9, 9, 9];

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        string changedFilePath;
        long commandId;

        using (FileStream openDatabase = GameStandIn.OpenDatabase(workspace))
        {
            changedFilePath = workspace.WriteSaveFile(CHANGED_FILE_NAME, contentWrittenAfterTheBackup);
            commandId = WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, backup.FileName);
            WaitForAnswer(channel, commandId, ModCommandState.Ready, watcher);

            long deadlineUnixMilliseconds = ModProtocol.ReadLong(ReadChannelFile(channel.AnnouncementFilePath), ModProtocol.COMMAND_DEADLINE_KEY);

            Assert.InRange(
                deadlineUnixMilliseconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                (long)(FAST_TIMINGS.RestoreWaitTimeout - BACKUP_WAIT_TIMEOUT).TotalMilliseconds,
                (long)FAST_TIMINGS.RestoreWaitTimeout.TotalMilliseconds);

            WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, backup.FileName, commandId, isHandledByMod: true);
            Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);
        }

        AnnouncedCommand answer = WaitForAnswer(channel, commandId, ModCommandState.Failed, watcher);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Contains("Nothing was changed", answer.Text, StringComparison.Ordinal);
        Assert.Equal(contentWrittenAfterTheBackup, File.ReadAllBytes(changedFilePath));
        Assert.DoesNotContain(workspace.Repository.ListBackups(workspace.Identity), static candidate => candidate.Kind == BackupKind.PreRestore);
        WaitUntil(() => !Directory.Exists(workspace.Paths.RestoreStagingRootPath), "The restore that was given up left its staging folder in the game's folder.");
        Assert.Equal(0, ModProtocol.ReadLong(ReadChannelFile(channel.AnnouncementFilePath), ModProtocol.COMMAND_DEADLINE_KEY));
    }

    [Fact]
    public void ARestoreIsGivenUpAtTheMomentTheWatcherNamed()
    {
        TimeSpan shortRestoreWait = TimeSpan.FromSeconds(1);

        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS with { RestoreWaitTimeout = shortRestoreWait });
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        using FileStream openDatabase = GameStandIn.OpenDatabase(workspace);
        long commandId = WriteCommand(channel, ModProtocol.RESTORE_COMMAND, workspace.Identity, backup.FileName);
        WaitForAnswer(channel, commandId, ModCommandState.Ready, watcher);
        long deadlineUnixMilliseconds = ModProtocol.ReadLong(ReadChannelFile(channel.AnnouncementFilePath), ModProtocol.COMMAND_DEADLINE_KEY);

        AnnouncedCommand answer = WaitForAnswer(channel, commandId, ModCommandState.Failed, watcher);

        Assert.True(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= deadlineUnixMilliseconds, "The watcher gave up before the moment it had named.");
        Assert.Contains("did not close the save in time", answer.Text, StringComparison.Ordinal);
        WaitUntil(() => !Directory.Exists(workspace.Paths.RestoreStagingRootPath), "The restore that was given up left its staging folder in the game's folder.");
    }

    [Fact]
    public void WhileABackupTakesLongTheWatcherSaysThatItIsBusyAndRenewsItsHeartbeat()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);

        // A sleeping character gets the game's full save, which the watcher waits for.
        game.Mod.IsPlayerAsleep = true;
        game.Mod.OnSaveGame = () =>
        {
            Thread.Sleep(SLOW_FULL_SAVE_TIME);
            WriteFullSave(workspace);
        };
        game.Start();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        Dictionary<string, string> firstBusyValueMap = WaitFor(
            () => TryReadChannelFile(channel.AnnouncementFilePath) is { } valueMap && IsBusy(valueMap) ? valueMap : null,
            $"The watcher never said that it was busy. Its log:{Environment.NewLine}{watcher.Log}");
        long firstBusyHeartbeat = ModProtocol.ReadLong(firstBusyValueMap, ModProtocol.HEARTBEAT_KEY);

        WaitUntil(
            () => TryReadChannelFile(channel.AnnouncementFilePath) is { } valueMap && IsBusy(valueMap) && ModProtocol.ReadLong(valueMap, ModProtocol.HEARTBEAT_KEY) > firstBusyHeartbeat,
            "The watcher did not renew its heartbeat while it was busy.");

        watcher.WaitForBackups(1);

        WaitUntil(
            () => TryReadChannelFile(channel.AnnouncementFilePath) is { } valueMap && !IsBusy(valueMap),
            "The busy mark stayed after the backup was made.");
    }

    [Fact]
    public void ACommandIsCarriedOutOnceHoweverOftenTheWatcherStarts()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        long commandId;

        using (RunningWatcher firstWatcher = new(workspace, FAST_TIMINGS))
        {
            firstWatcher.WaitForBackups(1);
            commandId = WriteCommand(channel, ModProtocol.BACKUP_NOW_COMMAND, workspace.Identity);
            WaitForAnswer(channel, commandId, ModCommandState.Done, firstWatcher);
        }

        int backupCountAfterTheCommand = workspace.Repository.ListBackups(workspace.Identity).Count;

        // The mod's file still holds the command of the first run.
        using RunningWatcher secondWatcher = new(workspace, FAST_TIMINGS);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Equal(backupCountAfterTheCommand, workspace.Repository.ListBackups(workspace.Identity).Count);
        Assert.Equal(new AnnouncedCommand(commandId, ModCommandState.Done, string.Empty), channel.TryReadAnnouncedCommand());
    }

    [Fact]
    public void ACommandGivenWhileTheWatcherWasNotRunningIsRefusedOnceItIsOld()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        CreateLuaDirectory(workspace);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        long commandIdFromLongAgo = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeMilliseconds();
        WriteCommand(channel, ModProtocol.BACKUP_NOW_COMMAND, workspace.Identity, commandId: commandIdFromLongAgo);

        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        AnnouncedCommand answer = WaitForAnswer(channel, commandIdFromLongAgo, ModCommandState.Failed, watcher);
        watcher.WaitForBackups(1);
        Thread.Sleep(NO_BACKUP_OBSERVATION_TIME);

        Assert.Contains("not running", answer.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(workspace.Repository.ListBackups(workspace.Identity), static backup => backup.Kind == BackupKind.Manual);
    }

    [Fact]
    public void AStopRequestEndsTheWatcher()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.WaitForBackups(1);

        WatcherCommands.RequestStop(workspace.Paths.CommandDirectoryPath);

        Assert.True(watcher.WaitForExit(BACKUP_WAIT_TIMEOUT), "The watcher did not end after a stop request.");
    }

    [Fact]
    public void TwoStopRequestsAtTheSameMomentAreOne()
    {
        using TestWorkspace workspace = new();
        string commandDirectoryPath = workspace.Paths.CommandDirectoryPath;
        WatcherCommands.RequestStop(commandDirectoryPath);
        string requestFilePath = Assert.Single(Directory.GetFiles(commandDirectoryPath));

        using (new FileStream(requestFilePath, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            WatcherCommands.RequestStop(commandDirectoryPath);
        }

        Assert.True(WatcherCommands.TryTakeStop(commandDirectoryPath));
        Assert.False(WatcherCommands.TryTakeStop(commandDirectoryPath));
    }

    [Fact]
    public void AStopRequestThatAnEarlierRunNeverTookDoesNotEndTheNextOne()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();

        // As when the computer is switched off while the watcher is too busy to look.
        WatcherCommands.RequestStop(workspace.Paths.CommandDirectoryPath);
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);

        Assert.Single(watcher.WaitForBackups(1));
        Assert.DoesNotContain("Stop requested", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGameHearsAtOnceThatTheWatcherHasStoppedAndThatItIsBack()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = CurrentProcessName() });
        workspace.WriteSampleSave();
        using SimulatedGame game = new(workspace);
        game.EnterMainMenu();

        using (RunningWatcher firstWatcher = new(workspace, FAST_TIMINGS))
        {
            WaitUntil(() => game.Mod.GetHealth() == PROTECTED_HEALTH, $"The game never heard of the watcher. Its log:{Environment.NewLine}{firstWatcher.Log}");
            WatcherCommands.RequestStop(workspace.Paths.CommandDirectoryPath);
            Assert.True(firstWatcher.WaitForExit(BACKUP_WAIT_TIMEOUT), "The watcher did not end after a stop request.");
        }

        // The heartbeat itself counts as old only after longer than this waits.
        WaitUntil(() => game.Mod.GetHealth() == STOPPED_HEALTH, "The game never heard that the watcher has stopped.");

        using RunningWatcher nextWatcher = new(workspace, FAST_TIMINGS);
        WaitUntil(() => game.Mod.GetHealth() == PROTECTED_HEALTH, $"The game never heard that the watcher is back. Its log:{Environment.NewLine}{nextWatcher.Log}");
    }

    [Fact]
    public void AWatcherThatStartsWithoutTheGameTakesBackThatItHasStopped()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        CreateLuaDirectory(workspace);

        using (RunningWatcher firstWatcher = new(workspace, FAST_TIMINGS))
        {
            WaitUntil(() => Directory.Exists(channel.DirectoryPath), $"The watcher never made its folder. Its log:{Environment.NewLine}{firstWatcher.Log}");
        }

        Assert.True(HasStopped(channel));

        using RunningWatcher nextWatcher = new(workspace, FAST_TIMINGS);
        WaitUntil(() => !HasStopped(channel), $"The watcher runs and still says that it has stopped. Its log:{Environment.NewLine}{nextWatcher.Log}");
    }

    [Fact]
    public void AWatcherThatStopsMakesNoFolderInAGameThatWasNeverStarted()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });

        using (RunningWatcher watcher = new(workspace, FAST_TIMINGS))
        {
            WaitUntil(() => File.Exists(workspace.Paths.StatusFilePath), $"The watcher never wrote its status. Its log:{Environment.NewLine}{watcher.Log}");
        }

        Assert.False(Directory.Exists(Path.GetDirectoryName(workspace.Paths.ModChannelDirectoryPath)));
    }

    [Fact]
    public void TheStatusFileSaysWhatTheWatcherDid()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME });
        workspace.WriteSampleSave();
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];

        WatcherStatus status = WaitFor(
            () => WatcherStatusStore.TryRead(workspace.Paths.StatusFilePath) is { BackupsMadeCount: > 0 } writtenStatus ? writtenStatus : null,
            "The status file never showed the backup.");

        Assert.Equal(Environment.ProcessId, status.WatcherProcessId);
        Assert.Equal(backup.FileName, status.LastBackupFile);
        Assert.Equal(workspace.Identity.ToString(), status.LastBackupSave);
        Assert.False(status.IsGameRunning);
        Assert.Equal(0, status.BackupsFailedCount);
    }

    private static string CurrentProcessName() => GameStandIn.GetProcessName();

    private static void WriteFullSave(TestWorkspace workspace) =>
        GameStandIn.WriteFullSave(workspace, FARMING_FILE_NAME, Encoding.UTF8.GetBytes(CONTENT_AFTER_SAVE));

    /// <summary>
    /// What happens comes after the mod's answer, and the game has written the live save only once the mod has reported it.
    /// </summary>
    private static void HoldTheLiveSaveUntilItIsReported(TestWorkspace workspace, SimulatedGame game, Action<ModScriptHost> happen, Func<ModReport, bool> isReported)
    {
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        game.Mod.OnLiveSavePart = partName =>
        {
            if (partName != ModScriptHost.LIVE_SAVE_BACKGROUND_PART)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                Thread.Sleep(BACKGROUND_SAVE_DELAY);
                happen(game.Mod);
                Waiting.Until(() => channel.TryReadReport() is ModReport report && isReported(report), "The mod never reported what happened to the character.");
                GameStandIn.WriteBackgroundSave(workspace);
            });
        };
    }

    private static RunningWatcher StartWatcherAndDieDuringItsCopy(TestWorkspace workspace, SimulatedGame game, string saveNameByThen = SAVE_NAME)
    {
        string backupDirectoryPath = workspace.Paths.GetBackupDirectoryPath(workspace.Identity);
        string heldFilePath = workspace.WriteSaveFile(FARMING_FILE_NAME, Encoding.UTF8.GetBytes(CONTENT_BEFORE_SAVE));
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        // The copy cannot end while a file of the save cannot be read.
        using FileStream heldFile = new(heldFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        WaitUntil(
            () => Directory.Exists(backupDirectoryPath) && Directory.EnumerateFiles(backupDirectoryPath, $"*{BackupNaming.PARTIAL_FILE_SUFFIX}").Any(),
            $"The watcher never began to copy. Its log:{Environment.NewLine}{watcher.Log}");
        game.Mod.SaveName = saveNameByThen;
        game.Mod.IsPlayerDead = true;
        WaitUntil(() => channel.TryReadReport() is { PlayerState: PlayerState.Dead } report && report.Identity.SaveName == saveNameByThen, "The mod never reported the death.");
        return watcher;
    }

    private static void WaitUntilTheBackupOfADeathIsDropped(RunningWatcher watcher) => WaitUntil(
        () => watcher.Log.Contains(DIED_MEANWHILE_LOG_TEXT, StringComparison.Ordinal),
        $"The watcher never dropped the backup of a character that died meanwhile. Its log:{Environment.NewLine}{watcher.Log}");

    private static string ReadArchivedText(string backupFilePath, string entryName) =>
        Encoding.UTF8.GetString(ReadArchivedBytes(backupFilePath, entryName));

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

    /// <summary>
    /// Only the game makes this folder, and without it the watcher writes nothing for the game.
    /// </summary>
    private static void CreateLuaDirectory(TestWorkspace workspace) =>
        Directory.CreateDirectory(Path.Combine(workspace.Paths.ZomboidUserPath, SimulatedGame.LUA_DIRECTORY_NAME));

    /// <summary>
    /// <paramref name="isHandledByMod"/> stands for a command that the mod has given up on.
    /// </summary>
    private static long WriteCommand(ModChannel channel, string command, SaveIdentity identity, string backupFileName = "", long? commandId = null, bool isHandledByMod = false)
    {
        long writtenCommandId = commandId ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        List<KeyValuePair<string, string>> pairs =
        [
            new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION)),
            new(ModProtocol.COMMAND_ID_KEY, ModProtocol.ToText(writtenCommandId)),
            new(ModProtocol.COMMAND_KEY, command),
            new(ModProtocol.COMMAND_SAVE_KEY, identity.ToString()),
            new(ModProtocol.COMMAND_BACKUP_FILE_KEY, backupFileName),
            new(ModProtocol.COMMAND_HANDLED_KEY, ModProtocol.ToText(isHandledByMod))
        ];

        Directory.CreateDirectory(channel.DirectoryPath);
        File.WriteAllText(channel.CommandFilePath, ModProtocol.Format(pairs));
        return writtenCommandId;
    }

    /// <summary>
    /// The mod leaves this when the player deletes a game on the Load screen.
    /// </summary>
    private static void WriteDeletedSave(ModChannel channel, SaveIdentity identity)
    {
        List<KeyValuePair<string, string>> pairs =
        [
            new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION)),
            new(ModProtocol.ToNumberedKey(1, ModProtocol.BACKUP_SAVE_KEY), identity.ToString())
        ];

        File.WriteAllText(channel.DeletedSavesFilePath, ModProtocol.Format(pairs));
    }

    /// <summary>
    /// Only the newest backup of the first gone game in the list is looked at.
    /// </summary>
    private static long WaitForDeletionTime(ModChannel channel, Func<long, bool> isExpected, RunningWatcher watcher)
    {
        Dictionary<string, string> listValueMap = WaitFor(
            () => TryReadChannelFile(channel.BackupListFilePath) is { } valueMap
                && valueMap.GetValueOrDefault("1.saveState") == ModProtocol.DELETED_SAVE_STATE
                && isExpected(ModProtocol.ReadLong(valueMap, "1.backupsDeletedUnixMs"))
                    ? valueMap
                    : null,
            $"The list never named the expected moment for the backups of the deleted game. The watcher's log:{Environment.NewLine}{watcher.Log}");

        return ModProtocol.ReadLong(listValueMap, "1.backupsDeletedUnixMs");
    }

    private static bool IsBackupListEmpty(ModChannel channel) =>
        TryReadChannelFile(channel.BackupListFilePath)?.GetValueOrDefault(ModProtocol.BACKUP_COUNT_KEY) == "0";

    private static AnnouncedCommand WaitForAnswer(ModChannel channel, long commandId, ModCommandState expectedState, RunningWatcher watcher) => WaitFor(
        () => channel.TryReadAnnouncedCommand() is { } answer && answer.CommandId == commandId && answer.State == expectedState ? answer : null,
        $"The watcher never answered the command with {expectedState}.");

    private static Dictionary<string, string>? TryReadChannelFile(string filePath)
    {
        try
        {
            using FileStream channelFile = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader channelFileReader = new(channelFile, Encoding.UTF8);

            return ModProtocol.TryParse(channelFileReader.ReadToEnd(), out Dictionary<string, string> valueMap) ? valueMap : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> ReadChannelFile(string filePath) =>
        WaitFor(() => TryReadChannelFile(filePath), $"{Path.GetFileName(filePath)} could not be read whole.");

    private static bool IsBusy(Dictionary<string, string> watcherValueMap) =>
        watcherValueMap.GetValueOrDefault(ModProtocol.BUSY_KEY) == ModProtocol.TRUE_VALUE;

    private static bool HasStopped(ModChannel channel) =>
        ReadChannelFile(channel.AnnouncementFilePath).GetValueOrDefault(ModProtocol.STOPPED_KEY) == ModProtocol.TRUE_VALUE;

    private static SimulatedGame StartGameWithOptionsPage(TestWorkspace workspace)
    {
        SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => WriteFullSave(workspace);
        game.Mod.BuildOptionsScreen();
        game.Start();
        return game;
    }

    private static BetterSavesOptions? TryReadSettingsFile(TestWorkspace workspace)
    {
        try
        {
            return BetterSavesOptionsStore.LoadOrCreate(BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Tries again while the running watcher reads the file, since it cannot be replaced then.
    /// </summary>
    private static RunningWatcher StartWatcherWhileItsFileIsHeld(TestWorkspace workspace)
    {
        string announcementFilePath = new ModChannel(workspace.Paths.ModChannelDirectoryPath).AnnouncementFilePath;

        using FileStream heldFile = new(announcementFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
        RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        Thread.Sleep(HELD_FILE_TIME);
        return watcher;
    }

    private static void WaitUntil(Func<bool> isReached, string failureMessage) => Waiting.Until(isReached, failureMessage);

    /// <summary>
    /// The mod's report still holds that live save afterwards.
    /// </summary>
    private static void RunAWatcherUntilItLogsTheFramesOfALiveSave(TestWorkspace workspace)
    {
        using RunningWatcher watcher = new(workspace, FAST_TIMINGS);
        watcher.WaitForBackups(1);
        WaitUntil(
            () => watcher.Log.Contains(LIVE_SAVE_FRAMES_LOG_TEXT, StringComparison.Ordinal),
            $"The frames around the live save never reached the log. The watcher's log:{Environment.NewLine}{watcher.Log}");
    }

    private static TResult WaitFor<TResult>(Func<TResult?> tryGet, string failureMessage)
        where TResult : class => Waiting.For(tryGet, failureMessage);
}
