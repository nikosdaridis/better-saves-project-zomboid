using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModCommandTests : IDisposable
{
    private const long START_UNIX_MILLISECONDS = 1_795_000_000_000;
    private const string LUA_DIRECTORY_NAME = "Lua";
    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";
    private const string OTHER_SAVE_NAME = "AnotherSave";
    private const string CHARACTER_NAME = "Jane Doe";
    private const string SENT_STAGE = "sent";
    private const string WORKING_STAGE = "working";
    private const string LEAVING_STAGE = "leaving";
    private const string DONE_STAGE = "done";
    private const string FAILED_STAGE = "failed";

    // Each is a little longer than the wait it has to outlast in the mod script.
    private const int POLL_STEP_MILLISECONDS = 600;
    private const int FIRST_ANSWER_WAIT_MILLISECONDS = 8_000;
    private const int ANSWER_TIMEOUT_MILLISECONDS = 16_000;
    private const int SILENCE_LIMIT_MILLISECONDS = 46_000;
    private const int BUSY_LIMIT_MILLISECONDS = 181_000;

    // Under the five seconds in which the mod counts a heartbeat as recent.
    private const int BUSY_STEP_MILLISECONDS = 4_000;

    // Well past the 15 seconds in which a watcher that is free takes a command.
    private const int BUSY_WATCHER_MILLISECONDS = 60_000;
    private const int RESTORE_DEADLINE_MILLISECONDS = 90_000;
    private const int DEADLINE_MARGIN_MILLISECONDS = 20_000;
    private const int HEARTBEAT_LIFETIME_MILLISECONDS = 91_000;
    private const int RELOAD_LIFETIME_MILLISECONDS = 301_000;
    private const int MILLISECONDS_PER_MINUTE = 60_000;

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly string _luaDirectoryPath;
    private readonly string _saveKey;
    private ModScriptHost _mod;
    private long _nowUnixMilliseconds = START_UNIX_MILLISECONDS;

    public ModCommandTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _luaDirectoryPath = Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME);
        _saveKey = _workspace.Identity.ToString();
        _mod = LoadScripts();
    }

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void TheListOfBackupsIsReadWhenTheWatcherAnnouncesANewOne()
    {
        SaveIdentity otherIdentity = new(TestWorkspace.GAME_MODE, OTHER_SAVE_NAME);
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(otherIdentity, minutesAgo: 1),
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, "Jane Doe", "1993-07-21 09:40"),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Dead));
        Announce(backupListRevision: 5);

        AdvanceAndTick();
        List<ModBackupRow> backups = _mod.GetBackups(_saveKey);

        Assert.Equal([otherIdentity.ToString(), _saveKey], _mod.GetSavesWithBackups());
        Assert.Equal(2, backups.Count);
        Assert.Equal(_saveKey, backups[0].Save);
        Assert.Equal(BackupFileName(minutesAgo: 3), backups[0].File);
        Assert.Equal(START_UNIX_MILLISECONDS - (3 * MILLISECONDS_PER_MINUTE), backups[0].UnixMilliseconds);
        Assert.Equal("scheduled", backups[0].Why);
        Assert.Equal("full", backups[0].Completeness);
        Assert.Equal("Jane Doe", backups[0].CharacterName);
        Assert.Null(backups[0].Facts);
        Assert.Equal("1993-07-21 09:40", backups[0].GameDateText);
        Assert.Equal("alive", backups[0].PlayerState);
        Assert.Equal("dead", backups[1].PlayerState);

        WriteBackupList(revision: 6, Listing(_workspace.Identity, minutesAgo: 0), Listing(_workspace.Identity, minutesAgo: 3), Listing(_workspace.Identity, minutesAgo: 6));
        AdvanceAndTick();

        Assert.Equal(2, _mod.GetBackups(_saveKey).Count);

        Announce(backupListRevision: 6);
        AdvanceAndTick();

        Assert.Equal(3, _mod.GetBackups(_saveKey).Count);
    }

    [Theory]
    [InlineData("Jane Doe (219 h, 214 kills, healthy)", "Jane Doe", 219, 214, "healthy")]
    [InlineData("Jane Doe (0 h, 0 kills, a little hurt)", "Jane Doe", 0, 0, "a little hurt")]
    [InlineData("Jane (JD) Doe  (219 h, 214 kills, dead)", "Jane (JD) Doe", 219, 214, "dead")]
    [InlineData("Jane (9 h, 9 kills, healthy) (219 h, 214 kills, injured)", "Jane (9 h, 9 kills, healthy)", 219, 214, "injured")]
    [InlineData("(219 h, 214 kills, healthy)", "", 219, 214, "healthy")]
    public void TheNumbersBehindTheNameOfABackupAreTakenOffTheName(string characterText, string expectedName, int expectedHours, int expectedKills, string expectedCondition)
    {
        ModBackupRow backup = ReadBackupOf(characterText);

        Assert.Equal(expectedName, backup.CharacterName);
        Assert.Equal(new ModCharacterFacts(expectedHours, expectedKills, expectedCondition), backup.Facts);
    }

    [Theory]
    [InlineData("Jane (JD) Doe")]
    [InlineData("Jane Doe (219 h)")]
    [InlineData("")]
    public void ANameWithoutTheNumbersStaysAsItIs(string characterText)
    {
        ModBackupRow backup = ReadBackupOf(characterText);

        Assert.Equal(characterText, backup.CharacterName);
        Assert.Null(backup.Facts);
    }

    [Fact]
    public void TheBackupsOfASaveAreFoundEvenWhenTheGameSpellsItsModeAnotherWay()
    {
        _mod.GameMode = "Apocalypse 42";
        _mod.StartGame();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3));
        Announce(backupListRevision: 5);

        AdvanceAndTick();

        Assert.Equal($"Apocalypse 42/{TestWorkspace.SAVE_NAME}", _mod.GetLoadedSave());
        Assert.Single(_mod.GetBackups($"Apocalypse 42/{TestWorkspace.SAVE_NAME}"));
        Assert.Empty(_mod.GetBackups($"Apocalypse 42/{OTHER_SAVE_NAME}"));
    }

    [Fact]
    public void WithoutAWatcherFileTheModSaysThatTheWatcherIsMissing()
    {
        _mod.FrontEndTick();
        AdvanceAndTickInMenu();

        Assert.Equal("missing", _mod.GetHealth());
    }

    [Theory]
    [InlineData("0.1.0", "protected")]
    [InlineData("0.1.3", "protected")]
    [InlineData("0.10.0", "protected")]
    [InlineData("1.0.0", "protected")]
    [InlineData("0.0.9", "outdated")]
    [InlineData("0.0.1", "outdated")]
    [InlineData("0.0.0", "outdated")]
    [InlineData("", "outdated")]
    [InlineData("soon", "outdated")]
    public void AWatcherThatIsAliveIsProtectionUnlessItIsTooOld(string watcherVersion, string expectedHealth)
    {
        Announce(watcherVersion: watcherVersion);

        AdvanceAndTickInMenu();

        Assert.Equal(expectedHealth, _mod.GetHealth());
    }

    [Fact]
    public void OnAGameThatGivesTheModStorageOfItsOwnACommandIsLeftThereAndTakenUpAgainWhenTheScriptsLoadAnew()
    {
        ModChannel channelOfTheGame = new(_workspace.Paths.ModChannelDirectoryPath, _workspace.Paths.ModStorageChannelDirectoryPath);
        _mod = LoadScripts(hasModStorage: true);
        _mod.StartGame();

        Assert.True(_mod.BackUpNow().WasAsked);
        Assert.False(File.Exists(_channel.CommandFilePath));
        Assert.Equal(ModCommandKind.BackupNow, channelOfTheGame.TryReadCommand()?.Kind);

        _mod = LoadScripts(hasModStorage: true);

        Assert.True(_mod.IsBusy());
    }

    [Fact]
    public void AWatcherThatHasGoneQuietIsWaitedForBrieflyAndThenCalledStopped()
    {
        Announce();
        _nowUnixMilliseconds += HEARTBEAT_LIFETIME_MILLISECONDS;

        // The game has just loaded its scripts, and an idle watcher needs a moment to notice the game.
        _mod = LoadScripts();
        AdvanceAndTickInMenu();

        Assert.Equal("checking", _mod.GetHealth());

        AdvanceAndTickInMenu(FIRST_ANSWER_WAIT_MILLISECONDS - 1);

        Assert.Equal("checking", _mod.GetHealth());

        AdvanceAndTickInMenu(1);

        Assert.Equal("stopped", _mod.GetHealth());

        Announce();
        AdvanceAndTickInMenu();

        Assert.Equal("protected", _mod.GetHealth());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWatcherThatSaysThatItHasStoppedIsBelievedAtOnce(bool isGameStartedAnew)
    {
        Announce();
        AdvanceAndTickInMenu();
        Assert.Equal("protected", _mod.GetHealth());

        Announce(isStopped: true);
        if (isGameStartedAnew)
        {
            _mod = LoadScripts();
        }
        AdvanceAndTickInMenu();

        Assert.Equal("stopped", _mod.GetHealth());
        Assert.False(_mod.CanOpenBackupFolder());

        Announce();
        AdvanceAndTickInMenu();

        Assert.Equal("protected", _mod.GetHealth());
    }

    [Fact]
    public void ABackupAskedForIsLeftAsACommandTheWatcherCanRead()
    {
        _mod.StartGame();

        ModCommandOutcome outcome = _mod.BackUpNow();
        ModCommand? command = _channel.TryReadCommand();

        Assert.True(outcome.WasAsked);
        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.BackupNow, command.Kind);
        Assert.Equal(_workspace.Identity, command.Identity);
        Assert.Equal(_nowUnixMilliseconds, command.CommandId);
        Assert.True(_mod.IsBusy());

        ModCommandOutcome secondOutcome = _mod.BackUpNow();

        Assert.False(secondOutcome.WasAsked);
        Assert.Contains("busy", secondOutcome.Problem, StringComparison.Ordinal);
        Assert.Equal(command.CommandId, _channel.TryReadCommand()?.CommandId);

        Announce(commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTick();

        Assert.False(_mod.IsBusy());
        Assert.Equal(DONE_STAGE, _mod.GetActivity()?.Stage);

        // The next command gets a higher number, also when the clock has not moved.
        Assert.True(_mod.BackUpNow().WasAsked);
        Assert.True(_channel.TryReadCommand()?.CommandId > command.CommandId);
    }

    [Fact]
    public void OpenFolderIsLeftAsACommandWithTheSaveAndThePickedBackup()
    {
        string pickedFileName = BackupFileName(minutesAgo: 3);
        Announce();
        AdvanceAndTickInMenu();

        ModCommandOutcome outcome = _mod.OpenBackupFolder(_saveKey, pickedFileName);
        ModCommand? command = _channel.TryReadCommand();

        Assert.True(outcome.WasAsked);
        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.OpenFolder, command.Kind);
        Assert.Equal(_workspace.Identity, command.Identity);
        Assert.Equal(pickedFileName, command.BackupFileName);
        Assert.Equal(SENT_STAGE, _mod.GetActivity()?.Stage);

        Announce(commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();
        ModActivity? activity = _mod.GetActivity();

        Assert.False(_mod.IsBusy());
        Assert.NotNull(activity);
        Assert.Equal(DONE_STAGE, activity.Stage);
        Assert.Contains("File Explorer", activity.Text, StringComparison.Ordinal);

        Assert.True(_mod.OpenBackupFolder(_saveKey, string.Empty).WasAsked);
        Assert.Equal(string.Empty, _channel.TryReadCommand()?.BackupFileName);
    }

    [Fact]
    public void OpenFolderIsNotOfferedWhileTheHelperIsNotRunning()
    {
        Announce();
        AdvanceAndTickInMenu();

        Assert.True(_mod.CanOpenBackupFolder());

        // Step by step, since a jump of the clock looks like a computer that slept.
        for (int silentMilliseconds = 0; silentMilliseconds < HEARTBEAT_LIFETIME_MILLISECONDS; silentMilliseconds += POLL_STEP_MILLISECONDS)
        {
            AdvanceAndTickInMenu();
        }

        Assert.Equal("stopped", _mod.GetHealth());
        Assert.False(_mod.CanOpenBackupFolder());
    }

    [Fact]
    public void DeletingTheBackupsOfAGoneGameIsLeftAsACommandWithTheSave()
    {
        Announce();
        AdvanceAndTickInMenu();

        ModCommandOutcome outcome = _mod.DeleteBackups(_saveKey);
        ModCommand? command = _channel.TryReadCommand();

        Assert.True(outcome.WasAsked);
        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.DeleteBackups, command.Kind);
        Assert.Equal(_workspace.Identity, command.Identity);
        Assert.Equal("Deleting the backups...", _mod.GetActivity()?.Text);

        Announce(commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.False(_mod.IsBusy());
        Assert.Equal(new ModActivity("delete-backups", DONE_STAGE, "The backups are in the Recycle Bin.", IsWarning: false), _mod.GetActivity());
    }

    [Fact]
    public void AWatcherThatStopsWhileItDeletesBackupsIsGivenUpOn()
    {
        AdvanceAndTickInMenu();
        _mod.DeleteBackups(_saveKey);
        Announce(commandId: ReadCommandId(), commandState: ModCommandState.Working);
        AdvanceAndTickInMenu();

        AdvanceAndTickInMenu(SILENCE_LIMIT_MILLISECONDS);

        Assert.False(_mod.IsBusy());
        Assert.Equal(new ModActivity("delete-backups", FAILED_STAGE, "Better Saves stopped before it had finished.", IsWarning: true), _mod.GetActivity());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletedGamesWaitForTheWatcherAlsoWhenTheScriptsLoadAnew(bool hasModStorage)
    {
        SaveIdentity otherIdentity = new(TestWorkspace.GAME_MODE, OTHER_SAVE_NAME);
        ModChannel channel = hasModStorage ? new(_workspace.Paths.ModChannelDirectoryPath, _workspace.Paths.ModStorageChannelDirectoryPath) : _channel;
        _mod = LoadScripts(hasModStorage);
        _mod.NoteDeletedSave(_saveKey);
        _mod = LoadScripts(hasModStorage);
        _mod.NoteDeletedSave(otherIdentity.ToString());

        Assert.Equal([_workspace.Identity, otherIdentity], channel.TakeDeletedSaves());

        _mod.NoteDeletedSave(_saveKey);

        Assert.Equal([_workspace.Identity], channel.TakeDeletedSaves());
        Assert.Empty(channel.TakeDeletedSaves());
    }

    [Fact]
    public void InTheMainMenuThereIsNoSaveToBackUp()
    {
        _mod.FrontEndTick();

        ModCommandOutcome outcome = _mod.BackUpNow();

        Assert.False(outcome.WasAsked);
        Assert.NotNull(outcome.Problem);
        Assert.Null(_channel.TryReadCommand());
    }

    [Fact]
    public void WithoutAnAnswerACommandFailsAndSaysThatTheWatcherIsNotAnswering()
    {
        _mod.StartGame();
        _mod.BackUpNow();

        AdvanceAndTick();

        Assert.True(_mod.IsBusy());

        AdvanceAndTick(ANSWER_TIMEOUT_MILLISECONDS);
        ModActivity? activity = _mod.GetActivity();

        Assert.False(_mod.IsBusy());
        Assert.NotNull(activity);
        Assert.Equal(FAILED_STAGE, activity.Stage);
        Assert.True(activity.IsWarning);
        Assert.Contains("not answering", activity.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ACommandIsWaitedForWhileTheWatcherIsBusyWithABackup()
    {
        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        long commandId = ReadCommandId();

        for (int elapsedMilliseconds = 0; elapsedMilliseconds < BUSY_WATCHER_MILLISECONDS; elapsedMilliseconds += POLL_STEP_MILLISECONDS)
        {
            Announce(isBusy: true);
            AdvanceAndTick();
        }

        Assert.True(_mod.IsBusy());
        Assert.Equal(SENT_STAGE, _mod.GetActivity()?.Stage);
        Assert.Contains("Finishing a backup first", _mod.GetActivity()?.Text, StringComparison.Ordinal);
        Assert.False(_channel.TryReadCommand()?.IsHandledByMod);

        Announce(commandId: commandId, commandState: ModCommandState.Working);
        AdvanceAndTick();

        Assert.Equal(WORKING_STAGE, _mod.GetActivity()?.Stage);
    }

    [Fact]
    public void WhileTheBackupIsUnpackedTheModKnowsHowFarItIs()
    {
        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        long commandId = ReadCommandId();

        Announce(commandId: commandId, commandState: ModCommandState.Working, commandProgressPercent: 0);
        AdvanceAndTick();
        ModActivity? startActivity = _mod.GetActivity();

        Announce(commandId: commandId, commandState: ModCommandState.Working, isBusy: true, commandProgressPercent: 47);
        AdvanceAndTick();
        ModActivity? middleActivity = _mod.GetActivity();

        Assert.Equal(0, startActivity?.ProgressPercent);
        Assert.Equal(47, middleActivity?.ProgressPercent);
        Assert.Equal(startActivity?.Text, middleActivity?.Text);

        // Once the backup is ready the game leaves the save, and there is nothing to measure.
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();

        Assert.Null(_mod.GetActivity()?.ProgressPercent);
        Assert.Equal(1, _mod.ExitToMenuCallCount);
    }

    [Fact]
    public void AWatcherThatStaysBusyForMinutesIsGivenUpOnAndToldSo()
    {
        _mod.StartGame();
        _mod.BackUpNow();

        for (int elapsedMilliseconds = 0; elapsedMilliseconds <= BUSY_LIMIT_MILLISECONDS; elapsedMilliseconds += BUSY_STEP_MILLISECONDS)
        {
            Announce(isBusy: true);
            AdvanceAndTick(BUSY_STEP_MILLISECONDS);
        }

        ModActivity? activity = _mod.GetActivity();

        Assert.False(_mod.IsBusy());
        Assert.Equal(FAILED_STAGE, activity?.Stage);
        Assert.Contains("busy for too long", activity?.Text, StringComparison.Ordinal);

        // The watcher reads the mark and leaves the command alone once it is free.
        Assert.True(_channel.TryReadCommand()?.IsHandledByMod);
    }

    [Fact]
    public void ABusyWatcherThatFallsSilentIsNotWaitedFor()
    {
        _mod.StartGame();
        _mod.BackUpNow();
        Announce(isBusy: true);
        AdvanceAndTick();

        AdvanceAndTick(SILENCE_LIMIT_MILLISECONDS);
        ModActivity? activity = _mod.GetActivity();

        Assert.False(_mod.IsBusy());
        Assert.Equal(FAILED_STAGE, activity?.Stage);
        Assert.Contains("not answering", activity?.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AWatcherThatStopsWhileItWorksOnACommandIsGivenUpOn()
    {
        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        Announce(commandId: ReadCommandId(), commandState: ModCommandState.Working);
        AdvanceAndTick();

        // A long unpacking with a heartbeat every moment is followed for as long as it takes.
        for (int elapsedMilliseconds = 0; elapsedMilliseconds < SILENCE_LIMIT_MILLISECONDS; elapsedMilliseconds += POLL_STEP_MILLISECONDS)
        {
            Announce(commandId: ReadCommandId(), commandState: ModCommandState.Working);
            AdvanceAndTick();
        }

        Assert.Equal(WORKING_STAGE, _mod.GetActivity()?.Stage);

        AdvanceAndTick(SILENCE_LIMIT_MILLISECONDS);
        ModActivity? activity = _mod.GetActivity();

        Assert.False(_mod.IsBusy());
        Assert.Equal(FAILED_STAGE, activity?.Stage);
        Assert.Contains("stopped before it had finished", activity?.Text, StringComparison.Ordinal);
        Assert.Equal(0, _mod.ExitToMenuCallCount);
    }

    [Fact]
    public void AWatcherFileCaughtHalfWrittenIsNeitherAnAnswerNorSilence()
    {
        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        long commandId = ReadCommandId();
        Announce(commandId: commandId, commandState: ModCommandState.Working);
        AdvanceAndTick();

        // The watcher is rewriting its file at the very moment the mod looks, long after the command was given.
        WriteHalfOfTheWatcherFile();
        AdvanceAndTick(ANSWER_TIMEOUT_MILLISECONDS);

        Assert.True(_mod.IsBusy());
        Assert.Equal(WORKING_STAGE, _mod.GetActivity()?.Stage);

        // The same on the way to the main menu, where the game loads the mod's script anew.
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();
        _mod = LoadScripts();
        WriteHalfOfTheWatcherFile();
        AdvanceAndTickInMenu();

        Assert.True(_mod.IsBusy());

        Announce(commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.Equal([_saveKey], _mod.LoadedSaves);
    }

    [Fact]
    public void AGoBackIsGivenUpOnlyAfterTheMomentTheWatcherNamed()
    {
        long commandId = AskForARestoreAndLeaveForTheMenu();
        long deadlineUnixMilliseconds = _nowUnixMilliseconds + RESTORE_DEADLINE_MILLISECONDS;

        // The game takes long to let go of the save, and the watcher keeps trying until the moment it named.
        while (_nowUnixMilliseconds < deadlineUnixMilliseconds + DEADLINE_MARGIN_MILLISECONDS - POLL_STEP_MILLISECONDS)
        {
            Announce(commandId: commandId, commandState: ModCommandState.Ready, commandDeadlineUnixMilliseconds: deadlineUnixMilliseconds);
            AdvanceAndTickInMenu();

            Assert.True(_mod.IsBusy());
        }

        // Without the watcher's own word that the time is up, the mod gives up a little later.
        Announce(commandId: commandId, commandState: ModCommandState.Ready, commandDeadlineUnixMilliseconds: deadlineUnixMilliseconds);
        AdvanceAndTickInMenu(POLL_STEP_MILLISECONDS * 2);
        ModActivity? activity = _mod.GetActivity();

        Assert.False(_mod.IsBusy());
        Assert.Equal(FAILED_STAGE, activity?.Stage);
        Assert.Contains("not put in place in time", activity?.Text, StringComparison.Ordinal);
        Assert.Empty(_mod.LoadedSaves);
    }

    [Fact]
    public void ARestoreFromInsideASaveLeavesForTheMenuOnceAndLoadsTheSaveWhenTheBackupIsInPlace()
    {
        string backupFileName = BackupFileName(minutesAgo: 3);
        _mod.StartGame();

        Assert.True(_mod.Restore(_saveKey, backupFileName).WasAsked);
        ModCommand? command = _channel.TryReadCommand();

        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.Restore, command.Kind);
        Assert.Equal(_workspace.Identity, command.Identity);
        Assert.Equal(backupFileName, command.BackupFileName);

        // The watcher checks and unpacks the backup while the game still has the save.
        Announce(commandId: command.CommandId, commandState: ModCommandState.Working);
        AdvanceAndTick();

        Assert.Equal(0, _mod.ExitToMenuCallCount);

        Announce(commandId: command.CommandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();
        AdvanceAndTick();

        Assert.Equal(1, _mod.ExitToMenuCallCount);
        Assert.Equal(LEAVING_STAGE, _mod.GetActivity()?.Stage);

        // On the way to its main menu the game loads its scripts anew, and the restore is still wanted.
        _mod = LoadScripts();
        AdvanceAndTickInMenu();

        Assert.Empty(_mod.LoadedSaves);
        Assert.True(_mod.IsBusy());

        Announce(commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();

        Assert.Equal([_saveKey], _mod.LoadedSaves);
        Assert.False(_mod.IsBusy());

        // Loading the save makes the game load its scripts once more, and they must not load it again.
        _mod = LoadScripts();
        AdvanceAndTickInMenu();
        _mod.StartGame();
        AdvanceAndTick();

        Assert.Empty(_mod.LoadedSaves);
        Assert.Equal(0, _mod.ExitToMenuCallCount);
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void OnceTheSaveIsLoadedTheWindowNoLongerSaysThatItIsBeingLoaded()
    {
        long commandId = AskForARestoreAndLeaveForTheMenu();
        Announce(commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.Equal("The backup is in place. Loading it...", _mod.GetActivity()?.Text);

        // The game keeps the scripts it has when the save uses the same mods as the main menu.
        _mod.StartGame();

        Assert.Equal("The backup is in place.", _mod.GetActivity()?.Text);
    }

    [Fact]
    public void WithoutTheModInTheMainMenuThePlayerLoadsTheSaveByHandAndIsToldWhatItIs()
    {
        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        long commandId = ReadCommandId();
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();

        Assert.Equal(1, _mod.ExitToMenuCallCount);

        // The mod runs only inside a save, so the watcher swaps it by itself and the player presses Continue.
        Announce(commandId: commandId, commandState: ModCommandState.Done);
        _nowUnixMilliseconds += MILLISECONDS_PER_MINUTE;
        _mod = LoadScripts();
        _mod.StartGame();
        AdvanceAndTick();

        Assert.Contains("backup you went back to", _mod.Draw(), StringComparison.Ordinal);
        Assert.Empty(_mod.LoadedSaves);
        Assert.Equal(0, _mod.ExitToMenuCallCount);
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void ARestoreAskedForInTheMainMenuLoadsNothingByItself()
    {
        AdvanceAndTickInMenu();

        Assert.True(_mod.Restore(_saveKey, BackupFileName(minutesAgo: 3)).WasAsked);
        long commandId = ReadCommandId();
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTickInMenu();

        Assert.Equal(0, _mod.ExitToMenuCallCount);

        Announce(commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.Empty(_mod.LoadedSaves);
        Assert.Equal(DONE_STAGE, _mod.GetActivity()?.Stage);
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void AMainMenuThatIsBusyIsNotInterruptedByLoadingTheSave()
    {
        long commandId = AskForARestoreAndLeaveForTheMenu();

        // The player has opened the options, or the game is already loading a save.
        _mod.IsMainMenuIdle = false;
        Announce(commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.Empty(_mod.LoadedSaves);
        Assert.Equal(DONE_STAGE, _mod.GetActivity()?.Stage);
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void ARestoreThatWasAskedForLongAgoLoadsNothingByItself()
    {
        long commandId = AskForARestoreAndLeaveForTheMenu();

        // The game was closed in between and is started again much later.
        Announce(commandId: commandId, commandState: ModCommandState.Done);
        _nowUnixMilliseconds += RELOAD_LIFETIME_MILLISECONDS;
        _mod = LoadScripts();
        AdvanceAndTickInMenu();

        Assert.Empty(_mod.LoadedSaves);
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void ARestoreTheWatcherRefusesSaysWhyAndLeavesTheGameWhereItIs()
    {
        const string REASON = "That backup no longer exists.";

        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        Announce(commandId: ReadCommandId(), commandState: ModCommandState.Failed, commandText: REASON);

        AdvanceAndTick();
        ModActivity? activity = _mod.GetActivity();

        Assert.NotNull(activity);
        Assert.Equal(FAILED_STAGE, activity.Stage);
        Assert.Equal(REASON, activity.Text);
        Assert.True(activity.IsWarning);
        Assert.Equal(0, _mod.ExitToMenuCallCount);
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void AfterADeathTheNewestBackupFromBeforeItIsTheOneToGoBackTo()
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,

            // Made on request after the death, so it holds the death.
            Listing(_workspace.Identity, minutesAgo: -2, PlayerState.Dead),

            // Made when the mod could not say whether the character was alive.
            Listing(_workspace.Identity, minutesAgo: 3),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive));
        Announce(backupListRevision: 5);
        AdvanceAndTick();

        _mod.IsPlayerDead = true;
        _mod.RaisePlayerDeath();
        _nowUnixMilliseconds += 3 * MILLISECONDS_PER_MINUTE;

        Assert.Equal(BackupFileName(minutesAgo: 3), _mod.FindBackupFileToGoBackTo(_saveKey));
    }

    [Theory]

    // Helpers before 1.0.5 can write down a dead character as a living one.
    [InlineData(false, 3)]

    // The next character has lived in the same save since, and died as well.
    [InlineData(true, -1)]
    public void ABackupFromAfterTheFirstFrameOfADeathIsOnlyTheOneToGoBackToWhenAnotherCharacterHasLivedSince(bool hasNextCharacterLived, int expectedMinutesAgo)
    {
        _mod.StartGame();
        _mod.IsPlayerDead = true;
        AdvanceAndTick();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: -1, PlayerState.Alive), Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive));
        Announce(backupListRevision: 5);
        _mod.IsPlayerDead = !hasNextCharacterLived;
        AdvanceAndTick();
        _nowUnixMilliseconds += 2 * MILLISECONDS_PER_MINUTE;
        _mod.IsPlayerDead = true;
        _mod.RaisePlayerDeath();

        AdvanceAndTick();

        Assert.Equal(BackupFileName(expectedMinutesAgo), _mod.FindBackupFileToGoBackTo(_saveKey));
    }

    [Theory]
    [InlineData(CharacterInfection.Bite)]
    [InlineData(CharacterInfection.Hidden)]
    public void AfterADeathByAnInfectionTheNewestBackupFromBeforeTheInfectionIsTheOneToGoBackTo(CharacterInfection infection)
    {
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 1, PlayerState.Dead, CHARACTER_NAME, infection: infection),
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME, infection: infection),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME, infection: infection),
            Listing(_workspace.Identity, minutesAgo: 150, PlayerState.Alive, CHARACTER_NAME),
            Listing(_workspace.Identity, minutesAgo: 151, PlayerState.Alive, CHARACTER_NAME));
        Announce(backupListRevision: 5);

        AdvanceAndTickInMenu();

        Assert.Equal(BackupFileName(minutesAgo: 150), _mod.FindBackupFileToGoBackTo(_saveKey));
    }

    [Fact]
    public void ACharacterWithoutABackupFromBeforeTheInfectionNeverGoesBackToAnotherCharacter()
    {
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 1, PlayerState.Dead, CHARACTER_NAME, infection: CharacterInfection.Bite),
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME, infection: CharacterInfection.Bite),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME, infection: CharacterInfection.Bite),
            Listing(_workspace.Identity, minutesAgo: 9, PlayerState.Alive, "An Earlier Survivor"));
        Announce(backupListRevision: 5);

        AdvanceAndTickInMenu();

        Assert.Equal(BackupFileName(minutesAgo: 3), _mod.FindBackupFileToGoBackTo(_saveKey));
    }

    [Fact]
    public void ABiteIsNamedAtOnceButAHiddenInfectionOnlyOnceTheCharacterHasDied()
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, infection: CharacterInfection.Hidden),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, infection: CharacterInfection.Bite),
            Listing(_workspace.Identity, minutesAgo: 9, PlayerState.Alive),
            Listing(_workspace.Identity, minutesAgo: 12, PlayerState.Dead, infection: CharacterInfection.Hidden),
            Listing(_workspace.Identity, minutesAgo: 15, PlayerState.Alive, infection: CharacterInfection.Hidden),
            Listing(_workspace.Identity, minutesAgo: 18, PlayerState.Alive, infection: CharacterInfection.Hidden));
        Announce(backupListRevision: 5);
        AdvanceAndTick();

        Assert.Equal([null, "bitten", null, "dead", "infected", "infected"], ReadTroubles());

        _mod.IsPlayerDead = true;
        _mod.RaisePlayerDeath();

        Assert.Equal(["infected", "bitten", null, "dead", "infected", "infected"], ReadTroubles());

        // What the next character has is its own secret again.
        _mod.IsPlayerDead = false;
        WriteBackupList(
            revision: 6,
            Listing(_workspace.Identity, minutesAgo: -5, PlayerState.Alive, infection: CharacterInfection.Hidden),
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, infection: CharacterInfection.Hidden));
        Announce(backupListRevision: 6);
        AdvanceAndTick();

        Assert.Equal([null, "infected"], ReadTroubles());
    }

    [Fact]
    public void FromTheMainMenuABackupThatSaysItHoldsADeathIsNotTheOneToGoBackTo()
    {
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Dead), Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive));
        Announce(backupListRevision: 5);

        AdvanceAndTickInMenu();

        Assert.Equal(BackupFileName(minutesAgo: 6), _mod.FindBackupFileToGoBackTo(_saveKey));
        Assert.Null(_mod.FindBackupFileToGoBackTo($"{TestWorkspace.GAME_MODE}/{OTHER_SAVE_NAME}"));
    }

    [Fact]
    public void AnExtraThatFailsIsWrittenToTheConsoleOnceAndStopsNothing()
    {
        _mod.Evaluate(
            """
            BetterSaves.runGuarded("testing a failure", function() error("it broke") end)
            BetterSaves.runGuarded("testing a failure", function() error("it broke again") end)
            """);

        string problem = Assert.Single(_mod.ReportedProblems);

        Assert.Contains("testing a failure failed", problem, StringComparison.Ordinal);
        Assert.Contains("it broke", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20_000, "just now")]
    [InlineData(5 * MILLISECONDS_PER_MINUTE, "5 min ago")]
    [InlineData(59 * MILLISECONDS_PER_MINUTE, "59 min ago")]
    [InlineData(150 * MILLISECONDS_PER_MINUTE, "2 h ago")]
    [InlineData(3 * 24 * 60 * MILLISECONDS_PER_MINUTE, "3 d ago")]
    public void TheAgeOfABackupIsSaidTheWayAPersonWould(long ageMilliseconds, string expectedText)
    {
        Assert.Equal(expectedText, _mod.DescribeAge(_nowUnixMilliseconds - ageMilliseconds));
    }

    private ModScriptHost LoadScripts(bool hasModStorage = false) => new(_luaDirectoryPath, () => _nowUnixMilliseconds, hasModStorage: hasModStorage);

    private long AskForARestoreAndLeaveForTheMenu()
    {
        _mod.StartGame();
        _mod.Restore(_saveKey, BackupFileName(minutesAgo: 3));
        long commandId = ReadCommandId();
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();

        Assert.Equal(1, _mod.ExitToMenuCallCount);

        _mod = LoadScripts();
        AdvanceAndTickInMenu();
        return commandId;
    }

    private long ReadCommandId()
    {
        ModCommand? command = _channel.TryReadCommand();

        Assert.NotNull(command);
        return command.CommandId;
    }

    private void Announce(
        string watcherVersion = REQUIRED_WATCHER_VERSION,
        long backupListRevision = 0,
        long commandId = 0,
        ModCommandState commandState = ModCommandState.None,
        string commandText = "",
        long commandDeadlineUnixMilliseconds = 0,
        bool isBusy = false,
        int? commandProgressPercent = null,
        bool isStopped = false)
    {
        bool wasWritten = _channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = watcherVersion,
            HeartbeatUnixMilliseconds = _nowUnixMilliseconds,
            IsStopped = isStopped,
            Settings = new BetterSavesOptions(),
            BackupListRevision = backupListRevision,
            CommandId = commandId,
            CommandState = commandState,
            CommandText = commandText,
            CommandDeadlineUnixMilliseconds = commandDeadlineUnixMilliseconds,
            IsBusy = isBusy,
            CommandProgressPercent = commandProgressPercent
        });

        Assert.True(wasWritten);
    }

    /// <summary>
    /// The watcher's file while it is being written, the first lines there and the last one not.
    /// </summary>
    private void WriteHalfOfTheWatcherFile() =>
        File.WriteAllText(_channel.AnnouncementFilePath, $"protocol=1\nwatcherVersion={REQUIRED_WATCHER_VERSION}\nheartbeatUnixMs={_nowUnixMilliseconds}\n");

    private void WriteBackupList(long revision, params BackupListing[] listings) =>
        Assert.True(_channel.TryWriteBackupList(revision, listings, TimeZoneInfo.Utc));

    private List<string?> ReadTroubles() => _mod.GetBackups(_saveKey).ConvertAll(static backup => backup.Trouble);

    private ModBackupRow ReadBackupOf(string characterText)
    {
        _mod.StartGame();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, characterText));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        return Assert.Single(_mod.GetBackups(_saveKey));
    }

    /// <summary>
    /// Describes a backup that was made the given number of minutes before the test began.
    /// </summary>
    private static BackupListing Listing(
        SaveIdentity identity,
        int minutesAgo,
        PlayerState? playerState = null,
        string? characterName = null,
        string? gameDateText = null,
        CharacterInfection? infection = null)
    {
        DateTimeOffset createdUtc = DateTimeOffset.FromUnixTimeMilliseconds(START_UNIX_MILLISECONDS).AddMinutes(-minutesAgo);

        return new BackupListing
        {
            Backup = new BackupDescriptor
            {
                FilePath = Path.Combine(@"C:\Backups", identity.GameMode, identity.SaveName, BackupFileName(minutesAgo)),
                Identity = identity,
                CreatedLocal = createdUtc.UtcDateTime,
                Kind = BackupKind.Scheduled,
                Completeness = SaveCompleteness.FullSave,
                SizeBytes = 1_000
            },
            CreatedUtc = createdUtc,
            Game = playerState is null && characterName is null && gameDateText is null
                ? null
                : new GameSnapshotInfo { PlayerState = playerState, CharacterName = characterName, GameDateText = gameDateText, Infection = infection }
        };
    }

    private static string BackupFileName(int minutesAgo) => BackupNaming.BuildFileName(
        DateTimeOffset.FromUnixTimeMilliseconds(START_UNIX_MILLISECONDS).AddMinutes(-minutesAgo).UtcDateTime,
        BackupKind.Scheduled,
        SaveCompleteness.FullSave);

    private void AdvanceAndTick(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _nowUnixMilliseconds += milliseconds;
        _mod.Tick();
    }

    private void AdvanceAndTickInMenu(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _nowUnixMilliseconds += milliseconds;
        _mod.FrontEndTick();
    }
}
