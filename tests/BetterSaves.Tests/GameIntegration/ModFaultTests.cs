using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;

namespace BetterSaves.Tests.GameIntegration;

/// <summary>
/// In each test the game or the helper fails the mod in one way.
/// </summary>
public sealed class ModFaultTests : IDisposable
{
    private const string LUA_DIRECTORY_NAME = "Lua";
    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";
    private const string SAVE_KEY = $"{TestWorkspace.GAME_MODE}/{TestWorkspace.SAVE_NAME}";
    private const string OTHER_GAME_MODE = "Survivor";
    private const string PICTURE_FILE_NAME = "better-saves-0123456789abcdef.png";
    private const long PICTURE_LENGTH_BYTES = 4;
    private const string GAME_PROBLEM = "the disk is full";
    private const string DONE_STAGE = "done";
    private const string FAILED_STAGE = "failed";
    private const string WINDOW = "BetterSavesWindow.instance";
    private const string LOAD_SCREEN = "MainScreen.instance.loadScreen";
    private const string BACK_UP_BUTTON = "backUpButton";
    private const string RESTORE_BUTTON = "restoreButton";
    private const string NO_PICTURE_TEXT = "No picture";

    private static readonly TimeSpan POLL_STEP = TimeSpan.FromMilliseconds(600);

    // Under the 45 seconds without a heartbeat after which the mod gives up on a command.
    private static readonly TimeSpan HEARTBEAT_STEP = TimeSpan.FromSeconds(30);

    // As long as BetterSavesClient.lua waits for a helper that says it is at work.
    private static readonly TimeSpan WORKING_LIMIT = TimeSpan.FromMinutes(15);

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private ModScriptHost _mod;
    private DateTimeOffset _now = new(2027, 1, 10, 14, 15, 0, TimeSpan.Zero);

    public ModFaultTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _mod = LoadScripts();

        // A save without its picture counts as a new game.
        _workspace.WriteSaveFile(BackupVerifier.SAVE_PICTURE_ENTRY_NAME, [1]);
    }

    public void Dispose() => _workspace.Dispose();

    [Theory]
    [InlineData("saveGame = nil", "nosavefunction")]
    [InlineData($"saveGame = function() error('{GAME_PROBLEM}', 0) end", GAME_PROBLEM)]
    public void AFullSaveThatTheGameCannotMakeIsAnsweredAsFailedAndTheNextLiveSaveWorks(string fault, string expectedProblem)
    {
        _mod.Evaluate(fault);
        _mod.IsPlayerAsleep = true;
        _mod.StartGame();
        Announce(requestId: 1);
        AdvanceAndTick();

        AssertAnswer(expectedRequestId: 1, SaveReply.Failed);
        Assert.EndsWith(expectedProblem, ReadReport().LastRequestResultText, StringComparison.Ordinal);

        _mod.IsPlayerAsleep = false;
        Announce(requestId: 2);
        AdvanceAndTick();
        TickThroughTheLiveSave();

        AssertAnswer(expectedRequestId: 2, SaveReply.SavedLive);
    }

    [Fact]
    public void ALiveSaveThatBreaksAtItsVeryEndIsStillAnswered()
    {
        _mod.OnLiveSavePart = partName =>
        {
            if (partName == ModScriptHost.LIVE_SAVE_BACKGROUND_PART)
            {
                // Only the next call fails, which sums up the live save.
                _mod.Evaluate($"local concat = table.concat table.concat = function() table.concat = concat error('{GAME_PROBLEM}', 0) end");
            }
        };
        _mod.StartGame();
        Announce(requestId: 1);
        AdvanceAndTick();
        TickThroughTheLiveSave();

        AssertAnswer(expectedRequestId: 1, SaveReply.Failed);
        Assert.EndsWith(GAME_PROBLEM, ReadReport().LastRequestResultText, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClockSetBackHidesSpiffoAndNothingElse()
    {
        _mod.StartGame();
        Announce(requestId: 1);
        AdvanceAndTick();
        _now += POLL_STEP;
        _mod.Draw();
        Assert.NotEmpty(_mod.DrawnPictures);

        _now -= TimeSpan.FromHours(1);
        _mod.Draw();

        Assert.Empty(_mod.DrawnPictures);
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void ASpiffoThatCannotBeDrawnIsReportedOnceAndTheBackupGoesOn()
    {
        _mod.StartGame();
        Announce(requestId: 1);
        AdvanceAndTick();
        _now += POLL_STEP;
        _mod.Evaluate($"getRenderer = function() error('{GAME_PROBLEM}', 0) end");

        _mod.Draw();
        _mod.Draw();

        Assert.Contains("drawing Spiffo failed", Assert.Single(_mod.ReportedProblems), StringComparison.Ordinal);
        TickThroughTheLiveSave();
        AssertAnswer(expectedRequestId: 1, SaveReply.SavedLive);
    }

    [Fact]
    public void WithTwoSavesOfOneNameTheBackupsOfNeitherAreGuessed()
    {
        ShowBackupsInMainMenu(ListBackup(minutesAgo: 3), ListBackup(minutesAgo: 6, identity: new SaveIdentity(OTHER_GAME_MODE, TestWorkspace.SAVE_NAME)));

        Assert.Empty(_mod.GetBackups($"Apocalypse/{TestWorkspace.SAVE_NAME}"));
        Assert.Single(_mod.GetBackups(SAVE_KEY));
    }

    [Fact]
    public void AGoBackWhoseSaveTheGameCannotLoadStillSaysThatTheBackupIsInPlace()
    {
        long commandId = AskToGoBackInASave();
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();
        Assert.Equal(1, _mod.ExitToMenuCallCount);

        _mod = LoadScripts();
        _mod.Evaluate($"MainScreen.continueLatestSave = function() error('{GAME_PROBLEM}', 0) end");
        Announce(commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        AssertActivity(DONE_STAGE, "The backup is in place.");
        Assert.False(_mod.IsBusy());
    }

    [Fact]
    public void AHelperThatStopsInTheMiddleOfAGoBackIsGivenUpOnAtOnce()
    {
        long commandId = AskToGoBackInASave();
        Announce(commandId: commandId, commandState: ModCommandState.Working);
        AdvanceAndTick();
        Assert.True(_mod.IsBusy());

        Announce(commandId: commandId, commandState: ModCommandState.Working, isStopped: true);
        AdvanceAndTick();

        AssertActivity(FAILED_STAGE, "Better Saves stopped before it had finished. Nothing was changed.");
        Assert.Equal(0, _mod.ExitToMenuCallCount);
    }

    [Fact]
    public void AHelperThatNeverFinishesACommandIsGivenUpOn()
    {
        long commandId = AskToGoBackInASave();

        for (TimeSpan waitedFor = TimeSpan.Zero; waitedFor <= WORKING_LIMIT; waitedFor += HEARTBEAT_STEP)
        {
            Assert.True(_mod.IsBusy());
            Announce(commandId: commandId, commandState: ModCommandState.Working);
            AdvanceAndTick(HEARTBEAT_STEP);
        }

        AssertActivity(FAILED_STAGE, "Better Saves did not finish in time. Nothing was changed.");
        Assert.Equal(0, _mod.ExitToMenuCallCount);
    }

    [Fact]
    public void ABackupWithoutASaveOfTheGameSaysSoWhateverItWasMadeFor()
    {
        string[] lines = OpenWindowInASave(
            ListBackup(minutesAgo: 3, BackupKind.Manual, SaveCompleteness.HotSave),
            ListBackup(minutesAgo: 6, BackupKind.Manual, SaveCompleteness.FullSave));

        Assert.Single(lines, "no full save");
        Assert.Single(lines, "you asked");
    }

    [Fact]
    public void AGameDateInAnotherFormIsShownAsItIs()
    {
        const string OTHER_FORM = "9 July, 14:05";

        Assert.Contains(OTHER_FORM, OpenWindowInASave(ListBackup(minutesAgo: 3, gameDateText: OTHER_FORM)));
    }

    [Fact]
    public void APictureWhoseFileIsGoneCostsOnlyThePicture()
    {
        Assert.Contains(NO_PICTURE_TEXT, OpenWindowInASave(WithPicture(ListBackup(minutesAgo: 3))));
        Assert.Empty(_mod.LoadedPicturePaths);
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void OnAScreenWithoutRoomForItThePictureIsLeftOutAndTheListStays()
    {
        string picturesDirectoryPath = Path.Combine(_workspace.Paths.ModChannelDirectoryPath, "pictures");
        Directory.CreateDirectory(picturesDirectoryPath);
        File.WriteAllBytes(Path.Combine(picturesDirectoryPath, PICTURE_FILE_NAME), new byte[PICTURE_LENGTH_BYTES]);
        _mod = LoadScripts(new UserInterfaceScreen(Width: 1_024, Height: 230, Fonts: null));

        string[] lines = OpenWindowInASave(WithPicture(ListBackup(minutesAgo: 3)));

        Assert.Contains("live save", lines);
        Assert.DoesNotContain(NO_PICTURE_TEXT, lines);
        Assert.Empty(_mod.LoadedPicturePaths);
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void ASaveWithoutBackupsIsPickedInTheWindowBesideTheOthers()
    {
        SaveIdentity otherIdentity = new(TestWorkspace.GAME_MODE, "AnotherSave");
        ShowBackupsInMainMenu(ListBackup(minutesAgo: 3, identity: otherIdentity));
        _mod.Evaluate(
            $$"""
            TestUi.saves = { { folder = [[{{TestWorkspace.GAME_MODE}}\{{TestWorkspace.SAVE_NAME}}]], gameMode = "{{TestWorkspace.GAME_MODE}}", hasModList = true, isModActive = true } }
            TestUi.openLoadScreen()
            TestUi.drawFrame()
            {{LOAD_SCREEN}}.betterSavesButton:forceClick()
            """);

        Assert.Contains("No backups of this save yet", DrawLines());
        Assert.Equal(
            $"{otherIdentity}, {SAVE_KEY}, picked {SAVE_KEY}",
            _mod.Evaluate($"local picker = {WINDOW}.savePicker return picker:getOptionData(1) .. ', ' .. picker:getOptionData(2) .. ', picked ' .. picker:getOptionData(picker.selected)").String);
    }

    [Fact]
    public void WhileTheHelperIsBusyThePressOfAButtonIsAnsweredAndNothingElseIsAsked()
    {
        OpenWindowInASave(ListBackup(minutesAgo: 3));
        Assert.True(_mod.BackUpNow().WasAsked);
        long commandId = ReadCommandId();

        // Without a frame in between the buttons do not know yet that the helper is busy.
        ClickWindowButton(RESTORE_BUTTON);
        ClickWindowButton(BACK_UP_BUTTON);

        Assert.True(_mod.Evaluate("return TestUi.findOpen('ISModalRichText') == nil").Boolean);
        Assert.Contains("Better Saves is still busy with the last thing you asked for.", DrawLines());
        Assert.Equal(commandId, ReadCommandId());
    }

    [Fact]
    public void TheRowUnderTheMouseStandsOut()
    {
        OpenWindowInASave(ListBackup(minutesAgo: 3), ListBackup(minutesAgo: 6));
        int rectCountBefore = CountDrawnRects();

        _mod.Evaluate($"{WINDOW}.list.mouseoverselected = 2");

        Assert.Equal(rectCountBefore + 1, CountDrawnRects());
    }

    [Fact]
    public void AGameThatDoesNotSayItsSystemCountsAsWindows()
    {
        _mod.Evaluate("isSystemWindows = nil");

        Assert.Contains("Active", OpenWindowInASave(ListBackup(minutesAgo: 3)));
    }

    private ModScriptHost LoadScripts(UserInterfaceScreen? screen = null) =>
        new(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _now.ToUnixTimeMilliseconds(), hasUserInterface: true, screen: screen);

    private long AskToGoBackInASave()
    {
        BackupListing backup = ListBackup(minutesAgo: 3);
        ShowBackupsInASave(backup);
        Assert.True(_mod.Restore(SAVE_KEY, backup.Backup.FileName).WasAsked);
        return ReadCommandId();
    }

    private string[] OpenWindowInASave(params BackupListing[] backups)
    {
        ShowBackupsInASave(backups);
        _mod.Evaluate("MainScreen.instance.betterSavesButton:forceClick()");
        return DrawLines();
    }

    private void ShowBackupsInASave(params BackupListing[] backups)
    {
        _mod.StartGame();
        Assert.True(_channel.TryWriteBackupList(revision: 1, backups, TimeZoneInfo.Utc));
        Announce();
        AdvanceAndTick();
    }

    private void ShowBackupsInMainMenu(params BackupListing[] backups)
    {
        _mod.EnterMainMenu();
        Assert.True(_channel.TryWriteBackupList(revision: 1, backups, TimeZoneInfo.Utc));
        Announce();
        AdvanceAndTickInMenu();
    }

    private void Announce(long requestId = 0, long commandId = 0, ModCommandState commandState = ModCommandState.None, bool isStopped = false) =>
        Assert.True(_channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = REQUIRED_WATCHER_VERSION,
            HeartbeatUnixMilliseconds = _now.ToUnixTimeMilliseconds(),
            IsStopped = isStopped,
            Settings = new BetterSavesOptions(),
            RequestId = requestId,
            RequestUnixMilliseconds = _now.ToUnixTimeMilliseconds(),
            BackupListRevision = 1,
            CommandId = commandId,
            CommandState = commandState,
            CommandText = string.Empty
        }));

    private BackupListing ListBackup(
        int minutesAgo,
        BackupKind kind = BackupKind.Scheduled,
        SaveCompleteness completeness = SaveCompleteness.Live,
        SaveIdentity? identity = null,
        string gameDateText = "1993-07-21 09:40")
    {
        DateTimeOffset createdUtc = _now.AddMinutes(-minutesAgo);

        return new BackupListing
        {
            Backup = new BackupDescriptor
            {
                FilePath = Path.Combine(_workspace.RootPath, BackupNaming.BuildFileName(createdUtc.UtcDateTime, kind, completeness)),
                Identity = identity ?? _workspace.Identity,
                CreatedLocal = createdUtc.UtcDateTime,
                Kind = kind,
                Completeness = completeness,
                SizeBytes = 1_000
            },
            CreatedUtc = createdUtc,
            Game = new GameSnapshotInfo { PlayerState = PlayerState.Alive, CharacterName = "Jane Doe", GameDateText = gameDateText }
        };
    }

    private static BackupListing WithPicture(BackupListing backup) =>
        backup with { Picture = new SavePicture(backup.CreatedUtc, PICTURE_LENGTH_BYTES), PictureFileName = PICTURE_FILE_NAME };

    private ModReport ReadReport() => _channel.TryReadReport() ?? throw new InvalidDataException("The mod wrote no report.");

    private void AssertAnswer(long expectedRequestId, SaveReply expectedReply)
    {
        ModReport report = ReadReport();
        Assert.Equal((expectedRequestId, expectedReply), (report.LastRequestId, report.LastRequestReply));
    }

    private void AssertActivity(string expectedStage, string expectedText)
    {
        ModActivity? activity = _mod.GetActivity();
        Assert.Equal((expectedStage, expectedText), (activity?.Stage, activity?.Text));
    }

    private long ReadCommandId() => _channel.TryReadCommand()?.CommandId ?? throw new InvalidDataException("The mod left no command.");

    private void ClickWindowButton(string buttonName) => _mod.Evaluate($"{WINDOW}.{buttonName}:forceClick()");

    private string[] DrawLines() => _mod.Evaluate("return TestUi.drawFrame()").String.Split('\n');

    private int CountDrawnRects()
    {
        DrawLines();
        return (int)_mod.Evaluate("return #TestUi.drawnRects").Number;
    }

    private void TickThroughTheLiveSave()
    {
        for (int frameNumber = 1; frameNumber <= _mod.LiveSaveFrameCount; frameNumber++)
        {
            _mod.Tick();
        }
    }

    private void AdvanceAndTick(TimeSpan? step = null)
    {
        _now += step ?? POLL_STEP;
        _mod.Tick();
    }

    private void AdvanceAndTickInMenu()
    {
        _now += POLL_STEP;
        _mod.FrontEndTick();
    }
}
