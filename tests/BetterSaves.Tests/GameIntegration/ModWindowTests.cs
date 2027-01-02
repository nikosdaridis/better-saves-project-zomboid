using System.Globalization;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;
using BetterSaves.Updating;
using static BetterSaves.Tests.GameIntegration.ElementReader;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModWindowTests : IDisposable
{
    private const long START_UNIX_MILLISECONDS = 1_795_000_000_000;
    private const string LUA_DIRECTORY_NAME = "Lua";
    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";
    private const string NEWER_WATCHER_VERSION = "0.2.0";
    private const string TOO_OLD_WATCHER_VERSION = "0.0.9";
    private const string MOD_DIRECTORY_NAME = "WorkshopMod";
    private const string RELEASE_FILE_PATH = "common/Setup/release.txt";
    private const string RELEASE_FINGERPRINT = "3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4";
    // The id is the one in UserInterfaceStandIn.lua.
    private const string WORKSHOP_PAGE = "https://steamcommunity.com/sharedfiles/filedetails/?id=1234567890";
    private const string DISCUSSIONS_PAGE = "https://steamcommunity.com/sharedfiles/filedetails/discussions/1234567890";
    private const string REPORT_THREAD_PAGE = "https://steamcommunity.com/workshop/filedetails/discussion/3865082558/581691869211214090/";
    private const string PLAYER_TEXT_DIRECTORY_NAME = "PlayerTexts";
    private const string WORKSHOP_TEXT_FILE_NAME = "workshop.txt";
    private const string WORKSHOP_ID_KEY = "id=";
    private const string REPORT_COPIED = "Report copied. Paste it into the thread Report a problem.";
    private const string REPORT_COPIED_FOR_GITHUB = "Report copied. Paste it on GitHub.";
    private const string STEPS_WITH_A_WORKSHOP_PAGE = "Press Finish setup, then download the helper.";
    private const string STEPS_WITHOUT_A_WORKSHOP_PAGE = "Get the helper.";
    private const string MISSING_START = "One step left.";
    // The first helper with the entry in the Start menu.
    private const string WATCHER_VERSION_WITH_START_ENTRY = "1.0.1";
    private const string OFF_TITLE = "Better Saves is off";
    private const string START_AGAIN_LINE = $"{OFF_TITLE}. Open Better Saves - Start in the Windows Start menu.";
    private const string INSTALL_AGAIN_LINE = $"{OFF_TITLE}. Press Install again.";
    private const string GET_AGAIN_LINE = $"{OFF_TITLE}. Get the helper again.";
    private const string FINISH_SETUP = "Finish setup";
    private const string INSTALL_AGAIN = "Install again";
    private const string OUTDATED_LINE = "Better Saves needs an update.";
    private const string UPDATE_BY_HAND_LINE = "Active. Helper v0.2.0 is available.";
    private const string LINK_COPIED = "Link copied. Paste it into your browser.";
    private const string LINK_NOT_COPIED = "Get the helper at github.com/nikosdaridis/better-saves-project-zomboid";
    private const string RELEASES_PAGE = "https://github.com/nikosdaridis/better-saves-project-zomboid/releases";
    private const string INSTALLER_LINK = $"{HelperUpdater.RELEASES_ADDRESS}/v{NEWER_WATCHER_VERSION}/{HelperUpdater.INSTALLER_FILE_NAME}";
    private const string UPDATING_LINE = "Updating to v0.2.0...";
    private const string UNREACHABLE_LINE = "Update v0.2.0 failed: GitHub could not be reached. The next start tries again.";
    private const string WRONG_FILE_LINE = "Update v0.2.0 failed: the file was not the right one. The next start tries again.";
    private const string NOT_INSTALLED_LINE = "Update v0.2.0 failed: Windows did not install it. The next start tries again.";
    private const string WAITING_LINE = "Update v0.2.0 goes in when you leave this save.";
    private const string ACTIVE = "Active";
    private const string UPDATE_START = "Updat";
    private const string MENU_BUTTON_TITLE = "Better Saves";
    private const string MENU_BUTTON_SETUP_TITLE = "Better Saves: finish setup";
    private const string PAUSE_MENU_BUTTON_TITLE = "Better Saves: backups";
    private const string NEW_HELPER_BUTTON_TITLE = "Better Saves: new helper";

    // Twice the BORDER_SPACING of BetterSavesWindow.lua.
    private const int MENU_BUTTON_TITLE_PADDING = 20;
    private const string OTHER_SAVE_NAME = "AnotherSave";
    private const string CHARACTER_NAME = "Jane Doe";
    private const long BYTES_PER_MEGABYTE = 1_048_576;
    private const int LISTINGS_ON_A_SCREEN = 4;

    // The FACTS_TEMPLATE and the TOTAL_TEMPLATE of BetterSavesWindow.lua, with the facts as BetterSavesClient.lua writes them.
    private const string WIDEST_FACTS = "(23999 h, 9999 kills, critical injuries)";
    private const string WIDEST_FACTS_LINE = "999 days, 9999 kills, critical injuries";
    private const string WIDEST_TOTAL_LINE = "250 backups, 999 MB";
    private const string BACK_UP_BUTTON = "backUpButton";
    private const string RESTORE_BUTTON = "restoreButton";
    private const string FOLDER_BUTTON = "folderButton";
    private const string WORKSHOP_BUTTON = "workshopButton";
    private const string REPORT_BUTTON = "reportButton";
    private const string CLOSE_BUTTON = "closeButton";
    private const string SETUP_BUTTON = "setupButton";
    private const string LINK_BUTTON = "linkButton";
    private const string SWITCH_ON_BUTTON = "switchOnButton";
    private const string SAVE_PICKER = "savePicker";
    private const string DELETE_BUTTON = "deleteButton";
    private const string DEATH_BUTTON_TITLE = "Go back to a backup";
    private const string YES = "YES";
    private const string NO = "NO";
    private const char ROW_SEPARATOR = '|';
    private const int POLL_STEP_MILLISECONDS = 600;

    // A little longer than BetterSavesClient.lua takes a heartbeat for a sign of life.
    private const int HEARTBEAT_LIFETIME_MILLISECONDS = 91_000;
    private const int MILLISECONDS_PER_MINUTE = 60_000;

    private const int ELAPSED_STEP_MILLISECONDS = 12_000;

    // Ten lines of the small font in these tests, each 16 dots high.
    private const double PROGRESS_BAR_WIDTH = 160;

    private const long PICTURE_LENGTH_BYTES = 4;

    private const string PICTURE_OLDER_PREFIX = "Picture ";

    // A margin of 50 dots and a logo of 800.
    private const double LOGO_RIGHT = 850;

    // As long as BetterSavesClient.lua keeps showing the last answer.
    private const int ACTIVITY_VISIBLE_MILLISECONDS = 20_000;

    private const string WINDOW = "BetterSavesWindow.instance";
    private const string MENU_BUTTON = "MainScreen.instance.betterSavesButton";
    private const string LOAD_SCREEN = "MainScreen.instance.loadScreen";
    private const string MOD_QUESTION = "ISModalRichText";
    private const string GAME_QUESTION = "ISModalDialog";
    private const string LIST = "list";
    private const string LIST_TYPE = "ISScrollingListBox";
    private const int FOUR_K_WIDTH = 3840;
    private const int FOUR_K_HEIGHT = 2160;

    // The OWN_SIZE and the MINIMUM_SIZE of BetterSavesWindow.lua.
    private const double PICTURE_OWN_SIDE = 256;
    private const double PICTURE_MINIMUM_SIDE = 64;

    // The red, green and blue of BetterSavesWindow.lua's COLOR.TEXT and COLOR.WARNING.
    private const string TEXT_COLOR = "0.9 0.9 0.9";
    private const string WARNING_COLOR = "1 0.6 0.3";

    // The TITLE_COLOR of BetterSavesUpdate.lua, with full opacity.
    private const string NEWS_COLOR = "0.6 0.8 1 1";

    // Too long for its place in the window at any text size.
    private const string LONG_CHARACTER_NAME = "Maximilian Alexander Featherstonehaugh-Worthington of Muldraugh";
    private const string LONG_ANSWER_START = "The backup failed: ";
    private const int LONG_ANSWER_LENGTH = 500;

    private static readonly string[] WINDOW_CONTROLS = [SETUP_BUTTON, LINK_BUTTON, SWITCH_ON_BUTTON, SAVE_PICKER, DELETE_BUTTON, LIST, RESTORE_BUTTON, BACK_UP_BUTTON, REPORT_BUTTON, WORKSHOP_BUTTON, FOLDER_BUTTON, CLOSE_BUTTON];

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly string _luaDirectoryPath;
    private readonly string _saveKey;
    private readonly SaveIdentity _otherIdentity = new(TestWorkspace.GAME_MODE, OTHER_SAVE_NAME);
    private readonly ModScriptHost _mod;
    private long _nowUnixMilliseconds = START_UNIX_MILLISECONDS;

    public static TheoryData<string> Languages => new(GameTranslation.Languages);

    public ModWindowTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _luaDirectoryPath = Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME);
        _saveKey = _workspace.Identity.ToString();
        _mod = new ModScriptHost(_luaDirectoryPath, () => _nowUnixMilliseconds, hasUserInterface: true);
    }

    public void Dispose()
    {
        try
        {
            // The mod catches its own failures, so a test would pass over them without this.
            Assert.Empty(_mod.ReportedProblems);
        }
        finally
        {
            _workspace.Dispose();
        }
    }

    [Fact]
    public void ThePauseMenuOpensTheWindowWithTheBackupsOfTheLoadedSave()
    {
        StartGameWithBackups();

        ClickMenuScreenButton();
        string frame = DrawFrame();

        Assert.Equal([BackupFileName(minutesAgo: 3), BackupFileName(minutesAgo: 6)], ReadWindowRows());
        Assert.Contains($"Better Saves: backups of {TestWorkspace.SAVE_NAME}", frame, StringComparison.Ordinal);
        Assert.Equal(ACTIVE, ReadStatusLine(_mod));

        Assert.Contains("3 min ago", frame, StringComparison.Ordinal);
        Assert.Contains("21 Jul 1993, 09:40", frame, StringComparison.Ordinal);
        Assert.Contains("No in-game date  (dead)", frame, StringComparison.Ordinal);

        // The newest backup is picked by itself, and the character is alive in it.
        Assert.Contains(CHARACTER_NAME, frame, StringComparison.Ordinal);
        Assert.DoesNotContain($"{CHARACTER_NAME},", frame, StringComparison.Ordinal);

        PickWindowRow(2);
        string secondFrame = DrawFrame();

        Assert.Contains($"{CHARACTER_NAME}, dead", secondFrame, StringComparison.Ordinal);

        Assert.False(IsWindowControlVisible(SAVE_PICKER));
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));
        Assert.False(IsWindowControlVisible(SWITCH_ON_BUTTON));
        Assert.True(IsWindowButtonUsable(BACK_UP_BUTTON));
        Assert.True(IsWindowButtonUsable(RESTORE_BUTTON));
    }

    [Fact]
    public void GoingBackAsksOnceMoreAndOnlyThenLeavesTheCommandForTheWatcher()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        PickWindowRow(2);

        ClickWindowButton(RESTORE_BUTTON);
        string? question = ReadConfirmationText();

        Assert.NotNull(question);
        Assert.Contains("6 min ago", question, StringComparison.Ordinal);
        Assert.Contains("kept as a backup", question, StringComparison.Ordinal);
        Assert.Contains("dead in this backup", question, StringComparison.Ordinal);
        Assert.Null(_channel.TryReadCommand());

        AnswerConfirmation(YES);
        ModCommand? command = _channel.TryReadCommand();
        string frame = DrawFrame();

        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.Restore, command.Kind);
        Assert.Equal(_workspace.Identity, command.Identity);
        Assert.Equal(BackupFileName(minutesAgo: 6), command.BackupFileName);
        Assert.Contains("Asking for the backup...", frame, StringComparison.Ordinal);

        Assert.False(IsWindowButtonUsable(RESTORE_BUTTON));
        Assert.False(IsWindowButtonUsable(BACK_UP_BUTTON));
    }

    [Fact]
    public void ABackupFromAfterABiteSaysSoInItsRowBehindTheNameAndInTheQuestion()
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:40", CharacterInfection.Bite),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:30"));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();
        DrawFrame();

        Assert.Equal(WARNING_COLOR, ReadDrawnColor("21 Jul 1993, 09:40  (bitten)"));
        Assert.Equal(WARNING_COLOR, ReadDrawnColor($"{CHARACTER_NAME}, bitten"));
        Assert.Equal(TEXT_COLOR, ReadDrawnColor("21 Jul 1993, 09:30"));

        ClickWindowButton(RESTORE_BUTTON);
        Assert.Contains("The character is bitten in this backup.", ReadConfirmationText(), StringComparison.Ordinal);
        AnswerConfirmation(NO);

        PickWindowRow(2);
        DrawFrame();
        Assert.Equal(TEXT_COLOR, ReadDrawnColor(CHARACTER_NAME));
        ClickWindowButton(RESTORE_BUTTON);
        Assert.DoesNotContain("in this backup", ReadConfirmationText(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInfectionThatTheGameHidesIsNotInTheWindowUntilTheCharacterHasDied()
    {
        _mod.StartGame();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:40", CharacterInfection.Hidden));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();

        Assert.DoesNotContain("infected", DrawFrame(), StringComparison.Ordinal);
        ClickWindowButton(RESTORE_BUTTON);
        Assert.DoesNotContain("infected", ReadConfirmationText(), StringComparison.Ordinal);
        AnswerConfirmation(NO);
        ClickWindowButton(CLOSE_BUTTON);

        DieAndOpenTheWindow();

        Assert.Equal(WARNING_COLOR, ReadDrawnColor("21 Jul 1993, 09:40  (infected)"));
        Assert.Equal(WARNING_COLOR, ReadDrawnColor($"{CHARACTER_NAME}, infected"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterADeathByABiteTheListOpensAtTheNewestBackupFromBeforeTheBite(bool canGameScrollToARow)
    {
        const int BITTEN_COUNT = 50;
        const int HEALTHY_COUNT = 10;
        const int MINUTES_FROM_BITE_TO_DEATH = 150;

        if (!canGameScrollToARow)
        {
            _mod.Evaluate("ISScrollingListBox.ensureVisible = nil");
        }

        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            [
                .. Enumerable.Range(1, BITTEN_COUNT).Select(minutesAgo => Listing(_workspace.Identity, minutesAgo, PlayerState.Alive, CHARACTER_NAME, infection: CharacterInfection.Bite)),
                .. Enumerable.Range(MINUTES_FROM_BITE_TO_DEATH, HEALTHY_COUNT).Select(minutesAgo => Listing(_workspace.Identity, minutesAgo, PlayerState.Alive, CHARACTER_NAME))
            ]);
        Announce(backupListRevision: 5);
        AdvanceAndTick();

        DieAndOpenTheWindow();

        Assert.Equal(BackupFileName(MINUTES_FROM_BITE_TO_DEATH), ReadPickedFile());

        // One bitten row above the picked one and two healthy ones below it are in view.
        int[] rowsInView = [BITTEN_COUNT, BITTEN_COUNT + 1, BITTEN_COUNT + 2, BITTEN_COUNT + 3];
        Assert.All(rowsInView, rowNumber => Assert.Equal(canGameScrollToARow, IsWindowRowInView(rowNumber)));
    }

    [Fact]
    public void AnsweringNoLeavesEverythingAsItIs()
    {
        StartGameWithBackups();
        _mod.IsPauseMenuOpen = true;
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(RESTORE_BUTTON);
        AnswerConfirmation(NO);
        DrawFrame();

        Assert.Null(_channel.TryReadCommand());
        Assert.Null(ReadConfirmationText());
        Assert.True(IsWindowButtonUsable(RESTORE_BUTTON));
        Assert.True(_mod.IsPaused);
        Assert.Equal(0, _mod.ExitToMenuCallCount);
    }

    [Fact]
    public void AGoBackFromThePauseMenuKeepsTheGamePausedUntilItLeavesForTheMainMenu()
    {
        StartGameWithBackups();
        _mod.IsPauseMenuOpen = true;
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(RESTORE_BUTTON);
        AnswerConfirmation(YES);
        long commandId = _channel.TryReadCommand()?.CommandId ?? 0;
        Announce(commandId: commandId, commandState: ModCommandState.Working);
        AdvanceAndTick();

        Assert.True(_mod.IsPaused);

        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();

        Assert.Equal(1, _mod.ExitToMenuCallCount);
        Assert.False(_mod.IsPaused);
    }

    [Fact]
    public void BackUpNowLeavesTheCommandAndTheWindowSaysHowFarItIs()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(BACK_UP_BUTTON);
        ModCommand? command = _channel.TryReadCommand();

        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.BackupNow, command.Kind);
        Assert.Contains("Asking for a backup...", DrawFrame(), StringComparison.Ordinal);

        Announce(backupListRevision: 5, commandId: command.CommandId, commandState: ModCommandState.Working);
        AdvanceAndTick();

        Assert.Contains("Making the backup...", DrawFrame(), StringComparison.Ordinal);

        // The watcher writes the new list before it says that the backup is made.
        WriteBackupList(revision: 6, Listing(_workspace.Identity, minutesAgo: 0), Listing(_workspace.Identity, minutesAgo: 3), Listing(_workspace.Identity, minutesAgo: 6));
        Announce(backupListRevision: 6, commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTick();
        string frame = DrawFrame();

        Assert.Contains("The backup is made.", frame, StringComparison.Ordinal);
        Assert.Equal(3, ReadWindowRows().Count);
        Assert.True(IsWindowButtonUsable(BACK_UP_BUTTON));
    }

    [Fact]
    public void OpenFolderAsksTheHelperToShowTheBackupsWithThePickedOneSelected()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        PickWindowRow(2);
        string pickedFileName = ReadPickedFile();

        Assert.True(ReadButtonRight(BACK_UP_BUTTON) < ReadButtonLeft(FOLDER_BUTTON));
        Assert.True(ReadButtonRight(FOLDER_BUTTON) < ReadButtonLeft(CLOSE_BUTTON));

        ClickWindowButton(FOLDER_BUTTON);
        ModCommand? command = _channel.TryReadCommand();

        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.OpenFolder, command.Kind);
        Assert.Equal(_workspace.Identity, command.Identity);
        Assert.Equal(pickedFileName, command.BackupFileName);
        Assert.Contains("Asking Better Saves to open the folder...", DrawFrame(), StringComparison.Ordinal);
        Assert.False(IsWindowButtonUsable(FOLDER_BUTTON));

        Announce(backupListRevision: 5, commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTick();

        DrawFrame();
        Assert.Equal("Opened in File Explorer", ReadStatusLine(_mod));
        Assert.True(IsWindowButtonUsable(FOLDER_BUTTON));
    }

    [Fact]
    public void WorkshopPageOpensTheModsPageInTheBrowserOrInSteamOverTheGame()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(WORKSHOP_BUTTON);

        Assert.Equal([WORKSHOP_PAGE], ReadOpenedPages());
        Assert.Empty(ReadPages("overlayPages"));

        _mod.Evaluate("TestUi.isSteamOverlayEnabled = true");
        ClickWindowButton(WORKSHOP_BUTTON);

        Assert.Equal([WORKSHOP_PAGE], ReadPages("overlayPages"));
        Assert.Single(ReadOpenedPages());
        Assert.Equal("Like the mod, ask for help, see what is new.", _mod.Evaluate($"return {WINDOW}.{WORKSHOP_BUTTON}.tooltip").String);
    }

    [Fact]
    public void ReportAProblemCopiesTheReportAndOpensTheDiscussionsOfTheMod()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(REPORT_BUTTON);

        Assert.Equal(_mod.Evaluate($"return BetterSaves.composeProblemReport('{_saveKey}')").String, ReadClipboard());
        Assert.Contains($"\nSave {_saveKey}, mod on\n", ReadClipboard(), StringComparison.Ordinal);
        Assert.Contains(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);
        Assert.Equal([DISCUSSIONS_PAGE], ReadOpenedPages());
        Assert.Empty(ReadPages("overlayPages"));

        _mod.Evaluate("TestUi.isSteamOverlayEnabled = true");
        ClickWindowButton(REPORT_BUTTON);

        Assert.Equal([DISCUSSIONS_PAGE], ReadPages("overlayPages"));
        Assert.Single(ReadOpenedPages());
        Assert.Equal("Copies a report for you to paste.", _mod.Evaluate($"return {WINDOW}.{REPORT_BUTTON}.tooltip").String);
    }

    [Fact]
    public void ReportAProblemOpensTheThreadForReportsOfThePublicMod()
    {
        _mod.Evaluate($"TestUi.workshopId = '{ReadPublicWorkshopId()}'");
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(REPORT_BUTTON);

        Assert.Contains(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);
        Assert.Equal([REPORT_THREAD_PAGE], ReadOpenedPages());
        Assert.Empty(ReadPages("overlayPages"));

        _mod.Evaluate("TestUi.isSteamOverlayEnabled = true");
        ClickWindowButton(REPORT_BUTTON);

        Assert.Equal([REPORT_THREAD_PAGE], ReadPages("overlayPages"));
        Assert.Single(ReadOpenedPages());
    }

    [Theory]
    [InlineData(WORKSHOP_BUTTON)]
    [InlineData(BACK_UP_BUTTON)]
    [InlineData(FOLDER_BUTTON)]
    [InlineData(RESTORE_BUTTON)]
    public void WhatToDoWithTheReportIsSaidUntilAnotherButtonIsPressed(string otherButton)
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(REPORT_BUTTON);
        Announce(backupListRevision: 5);
        AdvanceAndTick(ACTIVITY_VISIBLE_MILLISECONDS);
        Assert.Contains(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);

        ClickWindowButton(otherButton);
        if (otherButton == RESTORE_BUTTON)
        {
            AnswerConfirmation(YES);
        }

        Assert.DoesNotContain(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);
    }

    [Fact]
    public void InTheMainMenuTheReportIsAboutThePickedSaveAndItsLineGoesWithTheNextPress()
    {
        _mod.Evaluate("""TestUi.saves = { { folder = [[Sandbox\AnotherSave]], gameMode = "Sandbox", hasModList = true, isModActive = false } }""");
        _mod.EnterMainMenu();
        WriteBackupList(revision: 5, Listing(_otherIdentity, minutesAgo: 1), Listing(_workspace.Identity, minutesAgo: 3));
        Announce(backupListRevision: 5);
        AdvanceAndTickInMenu();
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(REPORT_BUTTON);

        Assert.Contains($"\nSave {_otherIdentity}, mod off\n", ReadClipboard(), StringComparison.Ordinal);

        _mod.Evaluate($"{WINDOW}.{SAVE_PICKER}.selected = 2 {WINDOW}:onSavePicked()");
        Assert.DoesNotContain(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);

        ClickWindowButton(REPORT_BUTTON);

        Assert.Contains($"\nSave {_saveKey}, ", ReadClipboard(), StringComparison.Ordinal);
        Assert.Contains(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);

        ClickWindowButton(SWITCH_ON_BUTTON);
        Assert.DoesNotContain(REPORT_COPIED, DrawFrame(), StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutTheHelperTheLineAboutTheReportStillComesFirst()
    {
        _mod.EnterMainMenu();
        AdvanceAndTickInMenu();
        DrawFrame();

        ClickWindowButton(REPORT_BUTTON);
        string frame = DrawFrame();

        Assert.Contains(REPORT_COPIED, frame, StringComparison.Ordinal);
        Assert.DoesNotContain(MISSING_START, frame, StringComparison.Ordinal);

        ClickWindowButton(SETUP_BUTTON);

        Assert.Contains(MISSING_START, DrawFrame(), StringComparison.Ordinal);
    }

    [Fact]
    public void InACopyThatIsNotFromTheWorkshopTheReportGoesToTheGitHubProject()
    {
        _mod.Evaluate("TestUi.workshopId = ''");
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        ClickWindowButton(REPORT_BUTTON);

        Assert.StartsWith("Better Saves report, ", ReadClipboard(), StringComparison.Ordinal);
        Assert.Contains(REPORT_COPIED_FOR_GITHUB, DrawFrame(), StringComparison.Ordinal);
        Assert.Empty(ReadOpenedPages());
    }

    [Fact]
    public void AReportThatCannotBeCopiedSaysSoAndOpensNoPage()
    {
        ModScriptHost mod = OpenWindowOnScreen(new UserInterfaceScreen(ModScriptHost.SCREEN_WIDTH, ModScriptHost.SCREEN_HEIGHT, Fonts: null), isInSave: true);
        mod.Evaluate("Clipboard = nil");

        mod.Evaluate($"{WINDOW}.{REPORT_BUTTON}:forceClick()");

        Assert.Contains("The report could not be copied.", mod.Evaluate("return TestUi.drawFrame()").String, StringComparison.Ordinal);
        Assert.Equal(0, mod.Evaluate("return #TestUi.openedPages").Number);
        Assert.Contains("copying the report failed: ", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);
    }

    [Fact]
    public void TheButtonsAtTheRightCloseTheGapOfAButtonThatIsNotThere()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        double margin = ReadBox(_mod, WINDOW).Right - ReadBox(_mod, $"{WINDOW}.{CLOSE_BUTTON}").Right;

        Assert.Equal(margin, ReadButtonLeft(CLOSE_BUTTON) - ReadButtonRight(FOLDER_BUTTON));
        Assert.Equal(margin, ReadButtonLeft(FOLDER_BUTTON) - ReadButtonRight(WORKSHOP_BUTTON));
        Assert.Equal(margin, ReadButtonLeft(WORKSHOP_BUTTON) - ReadButtonRight(REPORT_BUTTON));
        Assert.True(ReadButtonRight(BACK_UP_BUTTON) < ReadButtonLeft(REPORT_BUTTON));

        // A helper that has stopped opens no folder.
        AdvanceAndTick(HEARTBEAT_LIFETIME_MILLISECONDS);
        DrawFrame();

        Assert.False(IsWindowControlVisible(FOLDER_BUTTON));
        Assert.Equal(margin, ReadButtonLeft(CLOSE_BUTTON) - ReadButtonRight(WORKSHOP_BUTTON));
    }

    [Fact]
    public void ThePickedBackupShowsItsPictureAndOnlyThePickedOneIsLoaded()
    {
        string pictureFileName = WritePicture("better-saves-0123456789abcdef.png");
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:40") with
            {
                Picture = new SavePicture(DateTimeOffset.FromUnixTimeMilliseconds(START_UNIX_MILLISECONDS).AddMinutes(-3), PICTURE_LENGTH_BYTES),
                PictureFileName = pictureFileName
            },
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:30"));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();

        DrawFrame();
        List<string> drawnPictures = ReadDrawnPictures();

        string expectedPicturePath = Path.Combine(_workspace.Paths.ModChannelDirectoryPath, "pictures", pictureFileName);
        Assert.Equal([expectedPicturePath], drawnPictures);

        // A second frame draws the picture again and must not load it again.
        DrawFrame();

        Assert.Equal([expectedPicturePath], _mod.LoadedPicturePaths);

        PickWindowRow(2);
        string frame = DrawFrame();

        Assert.Contains("No picture", frame, StringComparison.Ordinal);
        Assert.Empty(ReadDrawnPictures());
        Assert.Single(_mod.LoadedPicturePaths);
    }

    [Fact]
    public void APictureOlderThanItsBackupSaysByHowMuchOnAStripAcrossItsBottom()
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            ListingWithPicture(minutesAgo: 3, TimeSpan.FromMinutes(6), "better-saves-0000000000000001.png"),
            ListingWithPicture(minutesAgo: 6, TimeSpan.FromSeconds(7.2), "better-saves-0000000000000002.png"),
            ListingWithPicture(minutesAgo: 9, TimeSpan.FromSeconds(45), "better-saves-0000000000000003.png"),
            ListingWithPicture(minutesAgo: 12, TimeSpan.FromHours(17.5), "better-saves-0000000000000004.png"),
            ListingWithPicture(minutesAgo: 15, TimeSpan.FromDays(3), "better-saves-0000000000000005.png"));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();

        DrawFrame();
        Box picture = Assert.Single(ReadDrawnBoxes(_mod, PICTURE_DRAWING));
        ElementText line = Assert.Single(ReadDrawnTexts(_mod), IsPictureOlderLine);
        Box strip = Assert.Single(ReadDrawnBoxes(_mod, RECT_DRAWING), box => IsStripOf(box, picture));

        Assert.Equal("Picture 6 min older", line.Text);
        Assert.True(strip.Contains(line.Box));
        Assert.InRange(strip.Height, line.Box.Height, picture.Height / 4);

        // As after a full save, this picture is only seconds older than its backup.
        PickWindowRow(2);
        DrawFrame();

        Assert.Single(ReadDrawnBoxes(_mod, PICTURE_DRAWING));
        Assert.DoesNotContain(ReadDrawnTexts(_mod), IsPictureOlderLine);
        Assert.DoesNotContain(ReadDrawnBoxes(_mod, RECT_DRAWING), box => IsStripOf(box, picture));

        Assert.Equal("Picture 45 s older", ReadPictureOlderLine(3));
        Assert.Equal("Picture 17 h older", ReadPictureOlderLine(4));
        Assert.Equal("Picture 3 d older", ReadPictureOlderLine(5));
    }

    [Theory]
    [InlineData("(219 h, 214 kills, healthy)", PlayerState.Alive, "9 days, 214 kills, healthy")]
    [InlineData("(47 h, 1 kills, a little hurt)", PlayerState.Alive, "1 day, 1 kill, a little hurt")]
    [InlineData("(23 h, 5312 kills, critical injuries)", PlayerState.Alive, "23 hours, 5312 kills, critical injuries")]
    [InlineData("(1 h, 0 kills, healthy)", PlayerState.Alive, "1 hour, 0 kills, healthy")]
    [InlineData("(0 h, 0 kills, healthy)", PlayerState.Alive, "0 hours, 0 kills, healthy")]
    [InlineData("(219 h, 215 kills, dead)", PlayerState.Dead, "9 days, 215 kills")]
    public void UnderTheNameStandTheDaysTheKillsAndTheHealthOfThePickedBackup(string facts, PlayerState playerState, string expectedLine)
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 3, playerState, $"{CHARACTER_NAME} {facts}"),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();
        DrawFrame();

        string expectedName = playerState == PlayerState.Dead ? $"{CHARACTER_NAME}, dead" : CHARACTER_NAME;
        ElementText name = Assert.Single(ReadDrawnTexts(_mod), text => text.Text == expectedName);
        ElementText line = Assert.Single(ReadDrawnTexts(_mod), text => text.Text == expectedLine);
        Assert.Equal(name.Box.X, line.Box.X);
        Assert.Equal(name.Box.Bottom, line.Box.Y);
        Assert.True(line.Box.Bottom < ReadBox(_mod, $"{WINDOW}.{RESTORE_BUTTON}").Y);

        // A backup from before version 1.0.3 has only the name.
        PickWindowRow(2);
        DrawFrame();

        Assert.Equal(name.Box.Y, Assert.Single(ReadDrawnTexts(_mod), static text => text.Text == CHARACTER_NAME).Box.Y);
        Assert.DoesNotContain(ReadDrawnTexts(_mod), static text => text.Text.Contains("kill", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(new[] { 2.34 }, "1 backup, 2.3 MB")]
    [InlineData(new[] { 38.6, 40.0 }, "2 backups, 79 MB")]
    [InlineData(new[] { 499.0, 500.0 }, "2 backups, 999 MB")]
    [InlineData(new[] { 500.0, 510.0 }, "2 backups, 1.0 GB")]
    [InlineData(new[] { 10_240.0, 20_480.0 }, "2 backups, 30 GB")]
    public void BesideBackUpNowStandsHowManyBackupsTheSaveHasAndHowMuchSpaceTheyTake(double[] sizesInMegabytes, string expectedLine)
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            [Listing(_otherIdentity, minutesAgo: 1), .. sizesInMegabytes.Select((size, index) => OfSize(Listing(_workspace.Identity, minutesAgo: 3 + index), size))]);
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();
        DrawFrame();

        Box total = Assert.Single(ReadDrawnTexts(_mod), text => text.Text == expectedLine).Box;
        Box backUpNow = ReadBox(_mod, $"{WINDOW}.{BACK_UP_BUTTON}");
        double margin = backUpNow.X - ReadBox(_mod, WINDOW).X;
        Assert.Equal(backUpNow.Right + margin, total.X);
        Assert.Equal(backUpNow.Y + backUpNow.Bottom, total.Y + total.Bottom);
        Assert.True(total.Right + margin <= ReadBox(_mod, $"{WINDOW}.{REPORT_BUTTON}").X);
    }

    [Fact]
    public void InTheMainMenuTheTotalIsAboutThePickedSaveAndStandsWhereBackUpNowWouldBe()
    {
        OpenWindowInMainMenu(
            OfSize(Listing(_workspace.Identity, minutesAgo: 3), megabytes: 20),
            OfSize(Listing(_workspace.Identity, minutesAgo: 6), megabytes: 30),
            OfSize(Listing(_otherIdentity, minutesAgo: 1), megabytes: 7) with { Absence = DeletedIn(TimeSpan.FromDays(30)) });
        Box total = Assert.Single(ReadDrawnTexts(_mod), static text => text.Text == "2 backups, 50 MB").Box;
        Box report = ReadBox(_mod, $"{WINDOW}.{REPORT_BUTTON}");

        Assert.False(IsWindowControlVisible(BACK_UP_BUTTON));
        Assert.Equal(ReadBox(_mod, $"{WINDOW}.{LIST}").X, total.X);
        Assert.Equal(report.Y + report.Bottom, total.Y + total.Bottom);

        // The line about a deleted game moves everything below it down.
        PickSave(2);
        DrawFrame();
        Box totalOfDeletedGame = Assert.Single(ReadDrawnTexts(_mod), static text => text.Text == "1 backup, 7.0 MB").Box;
        Box reportOfDeletedGame = ReadBox(_mod, $"{WINDOW}.{REPORT_BUTTON}");

        Assert.True(totalOfDeletedGame.Y > total.Y);
        Assert.Equal(reportOfDeletedGame.Y + reportOfDeletedGame.Bottom, totalOfDeletedGame.Y + totalOfDeletedGame.Bottom);
    }

    [Fact]
    public void ASaveWithoutBackupsHasNoTotal()
    {
        _mod.StartGame();
        Announce();
        AdvanceAndTick();
        ClickMenuScreenButton();

        string frame = DrawFrame();

        Assert.Contains("No backups of this save yet", frame, StringComparison.Ordinal);
        Assert.DoesNotContain(" MB", frame, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureNameThatTheHelperDidNotGiveIsNeverLoaded()
    {
        WritePicture("better-saves-0123456789abcdef.png");
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(_workspace.Identity, minutesAgo: 3) with
            {
                Picture = new SavePicture(DateTimeOffset.FromUnixTimeMilliseconds(START_UNIX_MILLISECONDS), PICTURE_LENGTH_BYTES),
                PictureFileName = @"..\..\better-saves-0123456789abcdef.png"
            });
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();

        Assert.Contains("No picture", DrawFrame(), StringComparison.Ordinal);
        Assert.Empty(_mod.LoadedPicturePaths);
    }

    [Fact]
    public void InsideASaveTheBackupsFollowTheLinesAboutTheHelperWithoutAGap()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        double listY = _mod.Evaluate("return BetterSavesWindow.instance.list.y").Number;
        double savesLineY = _mod.Evaluate("return BetterSavesWindow.instance.layout.savesLineY").Number;
        double pickerY = _mod.Evaluate("return BetterSavesWindow.instance.layout.pickerY").Number;

        Assert.Equal(savesLineY, pickerY);
        Assert.Equal(pickerY, listY);
    }

    [Fact]
    public void TheWindowEndsWhereWhatItShowsEnds()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();

        Box window = ReadBox(_mod, WINDOW);
        Box list = ReadBox(_mod, WINDOW + ".list");
        Box restore = ReadBox(_mod, WINDOW + ".restoreButton");
        Box close = ReadBox(_mod, WINDOW + ".closeButton");
        double margin = list.X - window.X;
        double detailsWidth = _mod.Evaluate($"return {WINDOW}.layout.detailsWidth").Number;
        List<ElementText> texts = ReadDrawnTexts(_mod);
        ElementText character = Assert.Single(texts, static text => text.Text == CHARACTER_NAME);

        // The title and one line about the helper.
        Assert.Equal(2, texts.Count(text => text.Box.Bottom <= list.Y));

        Assert.Equal(character.Box.X, restore.X);
        // The line with the days, the kills and the health is between them.
        Assert.InRange(restore.Y - character.Box.Bottom - character.Box.Height, 0, margin);

        Assert.Equal(window.Right - margin, character.Box.X + detailsWidth);
        Assert.Equal(window.Bottom - margin, close.Bottom);
    }

    [Fact]
    public void TheLineUnderTheTitleSaysWhatThePlayerAskedForAndThenAgainThatBackupsAreMade()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(BACK_UP_BUTTON);
        long commandId = _channel.TryReadCommand()?.CommandId ?? 0;
        Announce(backupListRevision: 5, commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTick();
        string frame = DrawFrame();

        Assert.Contains("The backup is made.", frame, StringComparison.Ordinal);
        Assert.DoesNotContain(ACTIVE, frame, StringComparison.Ordinal);

        _nowUnixMilliseconds += ACTIVITY_VISIBLE_MILLISECONDS;
        Announce(backupListRevision: 5, commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTick();
        DrawFrame();

        Assert.Equal(ACTIVE, ReadStatusLine(_mod));
    }

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsTheWindowFitsTheScreenAndEveryTextFitsItsPlace(string textSize, int screenWidth, int screenHeight) =>
        AssertWindowFits(InstalledGame.ReadScreen(textSize, screenWidth, screenHeight));

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void InEveryLanguageTheWindowFitsTheScreenAndEveryTextFitsItsPlace(string language) => Assert.All(
        InstalledGame.COMMON_SCREENS,
        screen => AssertWindowFits(InstalledGame.ReadScreen(screen, language), GameTranslation.Read(language)));

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsTheWidestFactsAndTheWidestTotalAreWhole(string textSize, int screenWidth, int screenHeight)
    {
        (List<ElementText> texts, double rightEnd) = DrawWidestTexts(textSize, screenWidth, screenHeight);

        Assert.True(Assert.Single(texts, static text => text.Text == WIDEST_FACTS_LINE).Box.Right <= rightEnd);
        Assert.Single(texts, static text => text.Text == WIDEST_TOTAL_LINE);
    }

    [InstalledGameFact]
    public void OnAScreenThatIsTooNarrowForThemTheTotalIsLeftOutAndTheFactsAreCutOff()
    {
        (List<ElementText> texts, double rightEnd) = DrawWidestTexts("4x", screenWidth: 1024, screenHeight: 768);

        Assert.DoesNotContain(texts, static text => text.Text.Contains(" backups, ", StringComparison.Ordinal));
        ElementText facts = Assert.Single(texts, static text => text.Text.StartsWith("999 days, 9999 kills", StringComparison.Ordinal));
        Assert.EndsWith("...", facts.Text, StringComparison.Ordinal);
        Assert.True(facts.Box.Right <= rightEnd);
    }

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsNoLineUnderTheTitleIsCutOff(string textSize, int screenWidth, int screenHeight) =>
        AssertNoStatusLineIsCutOff(InstalledGame.ReadScreen(textSize, screenWidth, screenHeight));

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void InEveryLanguageNoLineUnderTheTitleIsCutOff(string language) =>
        AssertNoStatusLineIsCutOff(InstalledGame.ReadScreen(InstalledGame.NARROWEST_COMMON_SCREEN, language), GameTranslation.Read(language));

    [Fact]
    public void NoTextOfTheWindowIsOnlyInEnglish()
    {
        UserInterfaceScreen screen = new(ModScriptHost.SCREEN_WIDTH, ModScriptHost.SCREEN_HEIGHT, Fonts: null);

        foreach ((bool isInSave, SaveAbsence? absence) in new (bool, SaveAbsence?)[] { (true, null), (false, null), (false, DeletedIn(new TimeSpan(28, 23, 0, 0))) })
        {
            ModScriptHost mod = OpenWindowOnScreen(screen, isInSave, releasedHelperVersion: NEWER_WATCHER_VERSION, absence: absence, translation: GameTranslation.CreateMarked());

            foreach (string watcherVersion in new[] { TOO_OLD_WATCHER_VERSION, REQUIRED_WATCHER_VERSION })
            {
                foreach (HelperUpdateState updateState in Enum.GetValues<HelperUpdateState>())
                {
                    Announce(backupListRevision: 5, watcherVersion: watcherVersion, updateState: updateState);
                    AssertShowsNoEnglish(mod);
                }
            }

            mod.Evaluate($"{WINDOW}.{(absence is null ? RESTORE_BUTTON : DELETE_BUTTON)}:forceClick()");
            AssertIsMarked(mod.Evaluate($"return TestUi.findOpen('{MOD_QUESTION}').text").String);
            mod.Evaluate($"TestUi.findOpen('{MOD_QUESTION}'):answer('{YES}')");
            long commandId = _channel.TryReadCommand()?.CommandId ?? throw new InvalidOperationException("The mod has sent no command.");

            foreach (ModCommandState commandState in Enum.GetValues<ModCommandState>())
            {
                Announce(backupListRevision: 5, commandId: commandId, commandState: commandState, commandText: "That backup no longer exists.");
                AssertShowsNoEnglish(mod);
            }

            Announce(backupListRevision: 5, isStopped: true);
            AssertShowsNoEnglish(mod);
            Assert.Empty(mod.ReportedProblems);
        }
    }

    [Fact]
    public void NoButtonOnAScreenOfTheGameIsOnlyInEnglish()
    {
        ModScriptHost mod = CreateMarkedMod();
        mod.EnterMainMenu();
        AssertIsMarked(mod.Evaluate($"return {LOAD_SCREEN}.betterSavesButton.title").String);

        mod = CreateMarkedMod();
        mod.StartGame();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3));
        Announce(backupListRevision: 5);
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        mod.Tick();
        mod.IsPlayerDead = true;
        mod.RaisePlayerDeath();
        mod.Evaluate("TestUi.showDeathScreenButtons() TestUi.drawFrame()");
        string titles = mod.Evaluate(
            """
            local titles = {}
            for _, element in ipairs(TestUi.openElements) do
                titles[#titles + 1] = element.Type == "ISButton" and element.title or nil
            end
            return table.concat(titles, "\n")
            """).String;

        Assert.NotEmpty(titles);
        AssertIsMarked(titles);
        Assert.Empty(mod.ReportedProblems);

        ModScriptHost CreateMarkedMod() => new(_luaDirectoryPath, () => _nowUnixMilliseconds, hasUserInterface: true, translation: GameTranslation.CreateMarked());
    }

    [InstalledGameFact]
    public void OnAFourKScreenWithTheLargestTextTheWindowTakesAThirdOfTheWidthAndShowsTheWholePicture()
    {
        GameFonts fonts = InstalledGame.ReadFonts("4x") ?? throw new InvalidOperationException("The game was not found.");
        ModScriptHost mod = OpenWindowOnScreen(new UserInterfaceScreen(FOUR_K_WIDTH, FOUR_K_HEIGHT, fonts), isInSave: true);
        Box window = ReadBox(mod, WINDOW);

        Assert.True(window.Width < FOUR_K_WIDTH / 3.0, $"The window is {window.Width} dots wide.");
        Assert.True(window.Height < FOUR_K_HEIGHT / 2.0, $"The window is {window.Height} dots tall.");

        // A line of the largest text is 38 dots tall, twice the 19 of the smallest.
        Assert.Equal(PICTURE_OWN_SIDE * 2, mod.Evaluate($"return {WINDOW}.layout.pictureSide").Number);
        Assert.Equal(PICTURE_OWN_SIDE * 2, mod.Evaluate($"return {WINDOW}.layout.detailsWidth").Number);
        Assert.Empty(mod.ReportedProblems);
    }

    [Fact]
    public void TheWindowStandsBesideTheGamesLogoWhereThereIsRoom()
    {
        _mod.Evaluate(
            """
            MainScreen.instance.logoTexture = { getWidth = function() return 800 end, getHeight = function() return 400 end }
            MainScreen.instance.calcLogoHeight = function() return 400 end
            """);
        StartGameWithBackups();

        ClickMenuScreenButton();
        double windowX = _mod.Evaluate("return BetterSavesWindow.instance.x").Number;

        Assert.True(windowX >= LOGO_RIGHT, $"The window starts at {windowX}, over the logo, which ends at {LOGO_RIGHT}.");
    }

    [Fact]
    public void WhileTheBackupIsUnpackedTheWindowShowsABarAndThePercent()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(RESTORE_BUTTON);
        AnswerConfirmation(YES);
        long commandId = _channel.TryReadCommand()?.CommandId ?? 0;

        Announce(commandId: commandId, commandState: ModCommandState.Working, commandProgressPercent: 47);
        AdvanceAndTick();
        string frame = DrawFrame();
        List<DrawnRect> rects = ReadDrawnRects();

        Assert.Contains("47%  Checking and unpacking the backup...", frame, StringComparison.Ordinal);

        DrawnRect bar = Assert.Single(rects, static rect => rect.Width == PROGRESS_BAR_WIDTH);
        DrawnRect filled = Assert.Single(rects, rect => rect.X == bar.X && rect.Y == bar.Y && rect.Width < bar.Width);

        Assert.Equal(Math.Floor(PROGRESS_BAR_WIDTH * 47 / 100.0), filled.Width);

        Announce(commandId: commandId, commandState: ModCommandState.Working, commandProgressPercent: 100);
        AdvanceAndTick();

        Assert.Contains("100%  Checking and unpacking the backup...", DrawFrame(), StringComparison.Ordinal);
    }

    [Fact]
    public void AStepThatCannotBeMeasuredCountsItsSeconds()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(BACK_UP_BUTTON);
        long commandId = _channel.TryReadCommand()?.CommandId ?? 0;
        Announce(commandId: commandId, commandState: ModCommandState.Working);
        AdvanceAndTick();

        Assert.Contains("Making the backup...  (0 s)", DrawFrame(), StringComparison.Ordinal);

        Announce(commandId: commandId, commandState: ModCommandState.Working);
        AdvanceAndTick(ELAPSED_STEP_MILLISECONDS);
        string frame = DrawFrame();

        Assert.Contains("Making the backup...  (12 s)", frame, StringComparison.Ordinal);
        Assert.DoesNotContain(ReadDrawnRects(), static rect => rect.Width == PROGRESS_BAR_WIDTH);
    }

    [Fact]
    public void AGoBackStillUnderWayAtTheMainMenuOpensTheWindowAgainUntilTheSaveLoads()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(RESTORE_BUTTON);
        AnswerConfirmation(YES);
        long commandId = _channel.TryReadCommand()?.CommandId ?? 0;
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTick();

        Assert.Equal(1, _mod.ExitToMenuCallCount);

        // On the way to the main menu the game resets its screens, the window with them.
        _mod.Evaluate("BetterSavesWindow.instance:close() MainScreen.instance.inGame = false");
        _mod.EnterMainMenu();
        Announce(commandId: commandId, commandState: ModCommandState.Ready);
        AdvanceAndTickInMenu();
        string frame = DrawFrame();

        Assert.True(IsWindowOpen());
        Assert.Contains("It goes in place once the game closes the save.", frame, StringComparison.Ordinal);

        Announce(commandId: commandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.Equal([_saveKey], _mod.LoadedSaves);
        Assert.False(IsWindowOpen());

        AdvanceAndTickInMenu();

        Assert.False(IsWindowOpen());
    }

    [Fact]
    public void ARowThePlayerHadPickedStaysPickedWhenTheListGrows()
    {
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        PickWindowRow(2);

        WriteBackupList(revision: 6, Listing(_workspace.Identity, minutesAgo: 0), Listing(_workspace.Identity, minutesAgo: 3), Listing(_workspace.Identity, minutesAgo: 6));
        Announce(backupListRevision: 6);
        AdvanceAndTick();
        DrawFrame();

        Assert.Equal(BackupFileName(minutesAgo: 6), ReadPickedFile());
    }

    [Fact]
    public void WithoutTheHelperTheMainMenuAsksToFinishTheSetupAndTheButtonOpensTheWorkshopPage()
    {
        _mod.EnterMainMenu();
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal("Better Saves: finish setup", ReadMenuScreenButtonTitle());

        ClickMenuScreenButton();
        string frame = DrawFrame();

        Assert.Contains($"{MISSING_START} {STEPS_WITH_A_WORKSHOP_PAGE}", frame, StringComparison.Ordinal);
        Assert.True(IsWindowButtonUsable(SETUP_BUTTON));
        Assert.False(IsWindowButtonUsable(RESTORE_BUTTON));
        Assert.False(IsWindowControlVisible(BACK_UP_BUTTON));

        ClickWindowButton(SETUP_BUTTON);

        Assert.Equal([WORKSHOP_PAGE], ReadOpenedPages());

        // The helper is installed and writes its first sign of life.
        Announce();
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal(ACTIVE, ReadStatusLine(_mod));
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));
        Assert.Equal("Better Saves", ReadMenuScreenButtonTitle());
    }

    [Fact]
    public void APlayerWhoHasJustSubscribedIsShownTheOneStepThatIsLeft()
    {
        _mod.EnterMainMenu();

        Assert.False(IsWindowOpen());

        _mod.FrontEndTick();

        Assert.True(IsWindowOpen());
        Assert.Contains("One step left.", DrawFrame(), StringComparison.Ordinal);

        _mod.Evaluate("BetterSavesWindow.instance:close()");
        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();

        Assert.False(IsWindowOpen());
    }

    [Theory]
    [InlineData(false, "No backups yet")]
    [InlineData(true, "No backups of this save yet")]
    public void TheTextOfAnEmptyListLiesOverTheListsOwnBackground(bool isInSave, string expectedText)
    {
        if (isInSave)
        {
            _mod.StartGame();
            Announce();
            AdvanceAndTick();
            ClickMenuScreenButton();
        }
        else
        {
            _mod.EnterMainMenu();
            _mod.FrontEndTick();
        }
        DrawFrame();

        List<string> drawingOrder = ReadDrawingOrder();

        Assert.InRange(drawingOrder.IndexOf($"{LIST_TYPE} {RECT_DRAWING}"), 0, drawingOrder.IndexOf(expectedText) - 1);
    }

    [Fact]
    public void AHelperThatIsInstalledNeverOpensTheWindowByItself()
    {
        _mod.EnterMainMenu();
        Announce();

        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();

        Assert.False(IsWindowOpen());
    }

    [Fact]
    public void AnUpdateThatWaitsForTheSaveSaysSoWhileEverythingKeepsWorking()
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        StartGameWithBackups();
        Announce(backupListRevision: 5, updateState: HelperUpdateState.Waiting);
        AdvanceAndTick();

        ClickMenuScreenButton();

        Assert.Contains($"{ACTIVE}. {WAITING_LINE}", DrawFrame(), StringComparison.Ordinal);
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));
        Assert.True(IsWindowButtonUsable(BACK_UP_BUTTON));
        Assert.True(IsWindowButtonUsable(RESTORE_BUTTON));

        // The first sign of life of the helper that the update brought.
        Announce(backupListRevision: 5, watcherVersion: NEWER_WATCHER_VERSION);
        AdvanceAndTick();
        string frame = DrawFrame();

        Assert.Contains(ACTIVE, frame, StringComparison.Ordinal);
        Assert.DoesNotContain(UPDATE_START, frame, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMainMenuShowsAnUpdateOnlyInTheWindow()
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        _mod.EnterMainMenu();
        Announce(updateState: HelperUpdateState.Waiting);

        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal(MENU_BUTTON_TITLE, ReadMenuScreenButtonTitle());
        Assert.False(IsWindowOpen());

        ClickMenuScreenButton();

        // Without a save to leave, the wait is over in a moment.
        Assert.Contains($"{ACTIVE}. {UPDATING_LINE}", DrawFrame(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HelperUpdateState.None, OUTDATED_LINE)]
    [InlineData(HelperUpdateState.Fetching, UPDATING_LINE)]
    [InlineData(HelperUpdateState.Installing, UPDATING_LINE)]
    [InlineData(HelperUpdateState.Unreachable, UNREACHABLE_LINE)]
    [InlineData(HelperUpdateState.WrongFile, WRONG_FILE_LINE)]
    [InlineData(HelperUpdateState.NotInstalled, NOT_INSTALLED_LINE)]
    public void AHelperThatIsTooOldForTheModSaysHowItsUpdateGoes(HelperUpdateState updateState, string expectedLine)
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        _mod.EnterMainMenu();
        Announce(watcherVersion: TOO_OLD_WATCHER_VERSION, updateState: updateState);
        AdvanceAndTickInMenu();
        ClickMenuScreenButton();

        Assert.Contains(expectedLine, DrawFrame(), StringComparison.Ordinal);
        Assert.Equal(MENU_BUTTON_TITLE, ReadMenuScreenButtonTitle());
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));
        Assert.False(IsWindowButtonUsable(RESTORE_BUTTON));
    }

    [Theory]
    [InlineData(HelperUpdateState.Unreachable, UNREACHABLE_LINE, true)]
    [InlineData(HelperUpdateState.WrongFile, WRONG_FILE_LINE, false)]
    [InlineData(HelperUpdateState.NotInstalled, NOT_INSTALLED_LINE, true)]
    public void AnUpdateThatFailedHasTheButtonForTheLinkUnlessItWouldBringTheSameWrongFile(HelperUpdateState updateState, string expectedLine, bool isLinkOffered)
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        _mod.EnterMainMenu();
        Announce(updateState: updateState);
        AdvanceAndTickInMenu();
        ClickMenuScreenButton();
        DrawFrame();

        Assert.Equal($"{ACTIVE}. {expectedLine}", ReadStatusLine(_mod));
        Assert.Equal(isLinkOffered, IsWindowControlVisible(LINK_BUTTON));

        if (isLinkOffered)
        {
            ClickWindowButton(LINK_BUTTON);

            Assert.Equal(INSTALLER_LINK, ReadClipboard());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMenuSaysThatANewerHelperIsOutWhichThePlayerFetches(bool isInSave)
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        if (isInSave)
        {
            _mod.StartGame();
        }
        else
        {
            _mod.EnterMainMenu();
        }
        double usualWidth = ReadBox(_mod, MENU_BUTTON).Width;
        ShowMenuBeside(NEWER_WATCHER_VERSION);
        ButtonLook usualLook = ReadMenuScreenButtonLook();
        string usualColor = ReadMenuScreenButtonColor();

        Assert.Equal(new ButtonLook(isInSave ? PAUSE_MENU_BUTTON_TITLE : MENU_BUTTON_TITLE, IsWarning: false), usualLook);

        ShowMenuBeside(REQUIRED_WATCHER_VERSION);

        Assert.Equal(new ButtonLook(NEW_HELPER_BUTTON_TITLE, IsWarning: false), ReadMenuScreenButtonLook());
        Assert.Equal(NEWS_COLOR, ReadMenuScreenButtonColor());
        Assert.Equal(usualWidth, ReadBox(_mod, MENU_BUTTON).Width);
        Assert.False(IsWindowOpen());

        ClickMenuScreenButton();
        DrawFrame();

        Assert.Equal(UPDATE_BY_HAND_LINE, ReadStatusLine(_mod));
        Assert.True(IsWindowButtonUsable(LINK_BUTTON));

        ShowMenuBeside(NEWER_WATCHER_VERSION);

        Assert.Equal(usualLook, ReadMenuScreenButtonLook());
        Assert.Equal(usualColor, ReadMenuScreenButtonColor());

        void ShowMenuBeside(string watcherVersion)
        {
            Announce(watcherVersion: watcherVersion, isUpdatedByHand: true);
            if (isInSave)
            {
                AdvanceAndTick();
            }
            else
            {
                AdvanceAndTickInMenu();
            }
            DrawFrame();
        }
    }

    [Fact]
    public void ThePauseMenuButtonIsMadeForItsLongestTitle()
    {
        _mod.StartGame();

        double titleWidth = _mod.Evaluate($"return getTextManager():MeasureStringX(UIFont.Small, '{NEW_HELPER_BUTTON_TITLE}')").Number;
        Box button = ReadBox(_mod, MENU_BUTTON);

        Assert.Equal(titleWidth + MENU_BUTTON_TITLE_PADDING, button.Width);

        AdvanceAndTick();
        DrawFrame();

        Assert.Equal(OFF_TITLE, ReadMenuScreenButtonTitle());
        Assert.Equal(button, ReadBox(_mod, MENU_BUTTON));
    }

    [Fact]
    public void TheMainMenuButtonIsMadeForItsLongestTitle()
    {
        _mod.EnterMainMenu();

        double titleWidth = _mod.Evaluate($"return getTextManager():MeasureStringX(UIFont.Small, '{MENU_BUTTON_SETUP_TITLE}')").Number;
        double buttonWidth = _mod.Evaluate("return MainScreen.instance.betterSavesButton.width").Number;
        double buttonRightEdge = _mod.Evaluate("local button = MainScreen.instance.betterSavesButton return button.x + button.width").Number;
        double gameButtonRightEdge = _mod.Evaluate("local button = MainScreen.instance.termsOfService return button.x + button.width").Number;

        Assert.Equal(titleWidth + MENU_BUTTON_TITLE_PADDING, buttonWidth);

        Assert.Equal(gameButtonRightEdge, buttonRightEdge);
        Assert.Equal(MENU_BUTTON_SETUP_TITLE, ReadMenuScreenButtonTitle());
    }

    [Theory]
    [InlineData(REQUIRED_WATCHER_VERSION, INSTALL_AGAIN_LINE)]
    [InlineData(WATCHER_VERSION_WITH_START_ENTRY, START_AGAIN_LINE)]
    public void WhileTheHelperIsOffTheMainMenuSaysSoAndTheWindowSaysHowToStartIt(string watcherVersion, string expectedLine)
    {
        _mod.EnterMainMenu();
        Announce(watcherVersion: watcherVersion);
        AdvanceAndTickInMenu();
        DrawFrame();
        ButtonLook usualLook = ReadMenuScreenButtonLook();

        Assert.Equal(MENU_BUTTON_TITLE, usualLook.Title);
        Assert.False(usualLook.IsWarning);

        Announce(watcherVersion: watcherVersion, isStopped: true);
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal(new ButtonLook(OFF_TITLE, IsWarning: true), ReadMenuScreenButtonLook());
        Assert.False(IsWindowOpen());

        ClickMenuScreenButton();
        DrawFrame();

        Assert.Equal(expectedLine, ReadStatusLine(_mod));
        Assert.Equal(INSTALL_AGAIN, ReadSetupButtonTitle());
        Assert.True(IsWindowButtonUsable(SETUP_BUTTON));

        ClickWindowButton(SETUP_BUTTON);

        Assert.Equal([WORKSHOP_PAGE], ReadOpenedPages());

        Announce(watcherVersion: watcherVersion);
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal(usualLook, ReadMenuScreenButtonLook());
        Assert.Equal(ACTIVE, ReadStatusLine(_mod));
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));
    }

    [Theory]
    [InlineData(false, FINISH_SETUP)]
    [InlineData(true, INSTALL_AGAIN)]
    public void ThePauseMenuSaysWhenTheSaveGetsNoBackups(bool wasTheHelperThere, string expectedSetupTitle)
    {
        StartGameWithBackups();
        DrawFrame();
        ButtonLook usualLook = ReadMenuScreenButtonLook();
        double usualWidth = ReadBox(_mod, MENU_BUTTON).Width;

        Assert.Equal(new ButtonLook(PAUSE_MENU_BUTTON_TITLE, IsWarning: false), usualLook);

        if (wasTheHelperThere)
        {
            Announce(backupListRevision: 5, isStopped: true);
        }
        else
        {
            File.Delete(_channel.AnnouncementFilePath);
        }
        AdvanceAndTick();
        DrawFrame();

        Assert.Equal(new ButtonLook(OFF_TITLE, IsWarning: true), ReadMenuScreenButtonLook());
        Assert.Equal(usualWidth, ReadBox(_mod, MENU_BUTTON).Width);

        ClickMenuScreenButton();
        DrawFrame();

        Assert.Equal(expectedSetupTitle, ReadSetupButtonTitle());

        Announce(backupListRevision: 5);
        AdvanceAndTick();
        DrawFrame();

        Assert.Equal(usualLook, ReadMenuScreenButtonLook());
    }

    [InstalledGameTheory]
    [InlineData("1x")]
    [InlineData("2x")]
    [InlineData("3x")]
    [InlineData("4x")]
    public void WithTheGamesOwnFontsEveryTitleFitsItsButton(string textSize)
    {
        GameFonts fonts = InstalledGame.ReadFonts(textSize) ?? throw new InvalidOperationException("The game was not found.");
        UserInterfaceScreen screen = new(FOUR_K_WIDTH, FOUR_K_HEIGHT, fonts);

        foreach (bool isInSave in new[] { false, true })
        {
            ModScriptHost mod = OpenWindowOnScreen(screen, isInSave);
            foreach ((string button, string title) in new[]
            {
                (MENU_BUTTON, OFF_TITLE),
                (MENU_BUTTON, NEW_HELPER_BUTTON_TITLE),
                (MENU_BUTTON, isInSave ? PAUSE_MENU_BUTTON_TITLE : MENU_BUTTON_SETUP_TITLE),
                ($"{WINDOW}.{SETUP_BUTTON}", FINISH_SETUP),
                ($"{WINDOW}.{SETUP_BUTTON}", INSTALL_AGAIN)
            })
            {
                double titleWidth = mod.Evaluate($"return getTextManager():MeasureStringX(UIFont.Small, '{title}')").Number;

                Assert.InRange(titleWidth, 1, ReadBox(mod, button).Width - MENU_BUTTON_TITLE_PADDING);
            }
            Assert.Empty(mod.ReportedProblems);
        }
    }

    [Fact]
    public void WhileTheHelperIsMissingTheSetupComesBeforeANewerHelper()
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        _mod.EnterMainMenu();

        AdvanceAndTickInMenu();
        string frame = DrawFrame();

        Assert.Equal(MENU_BUTTON_SETUP_TITLE, ReadMenuScreenButtonTitle());
        Assert.Contains("One step left.", frame, StringComparison.Ordinal);
        Assert.DoesNotContain(UPDATE_START, frame, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false, $"{MISSING_START} {STEPS_WITHOUT_A_WORKSHOP_PAGE}")]
    [InlineData(TOO_OLD_WATCHER_VERSION, false, OUTDATED_LINE)]
    [InlineData(REQUIRED_WATCHER_VERSION, false, UPDATE_BY_HAND_LINE)]
    [InlineData(REQUIRED_WATCHER_VERSION, true, GET_AGAIN_LINE)]
    public void InACopyThatIsNotFromTheWorkshopAButtonCopiesTheLinkToTheInstaller(string? watcherVersion, bool isStopped, string expectedLine)
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        _mod.Evaluate("TestUi.workshopId = ''");
        _mod.EnterMainMenu();
        if (watcherVersion is not null)
        {
            Announce(watcherVersion: watcherVersion, isStopped: isStopped);
        }
        AdvanceAndTickInMenu();
        ClickMenuScreenButton();

        Assert.Contains(expectedLine, DrawFrame(), StringComparison.Ordinal);
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));
        Assert.False(IsWindowControlVisible(WORKSHOP_BUTTON));

        ClickWindowButton(LINK_BUTTON);
        string frame = DrawFrame();

        Assert.Equal(INSTALLER_LINK, ReadClipboard());
        Assert.Contains(LINK_COPIED, frame, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedLine, frame, StringComparison.Ordinal);
        Assert.Empty(ReadOpenedPages());

        // The helper of the link is installed and writes its first sign of life.
        Announce(watcherVersion: NEWER_WATCHER_VERSION);
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal(ACTIVE, ReadStatusLine(_mod));
        Assert.False(IsWindowControlVisible(LINK_BUTTON));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(TOO_OLD_WATCHER_VERSION, true)]
    [InlineData(REQUIRED_WATCHER_VERSION, true)]
    public void InACopyFromTheWorkshopOnlyAnUpdateThatThePlayerFetchesShowsTheButtonForTheLink(string? watcherVersion, bool isLinkOffered)
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        _mod.EnterMainMenu();
        if (watcherVersion is not null)
        {
            Announce(watcherVersion: watcherVersion);
        }
        AdvanceAndTickInMenu();
        ClickMenuScreenButton();
        DrawFrame();

        Assert.Equal(isLinkOffered, IsWindowButtonUsable(LINK_BUTTON));
        Assert.Equal(!isLinkOffered, IsWindowButtonUsable(SETUP_BUTTON));

        if (watcherVersion is not null)
        {
            Announce(watcherVersion: watcherVersion, updateState: HelperUpdateState.Fetching);
            AdvanceAndTickInMenu();
            DrawFrame();

            Assert.False(IsWindowControlVisible(LINK_BUTTON));
        }
    }

    [Fact]
    public void ACopyThatIsNotFromAReleaseLeadsToThePageWithAllReleases()
    {
        _mod.Evaluate("TestUi.workshopId = ''");
        _mod.EnterMainMenu();
        AdvanceAndTickInMenu();
        DrawFrame();

        ClickWindowButton(LINK_BUTTON);

        Assert.Equal(RELEASES_PAGE, ReadClipboard());
        Assert.StartsWith(RELEASES_PAGE, INSTALLER_LINK, StringComparison.Ordinal);
    }

    [Fact]
    public void ThatTheLinkIsCopiedIsSaidUntilAnotherButtonIsPressed()
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(REPORT_BUTTON);

        ClickWindowButton(LINK_BUTTON);
        Announce(backupListRevision: 5);
        AdvanceAndTick(ACTIVITY_VISIBLE_MILLISECONDS);
        DrawFrame();

        Assert.Equal(LINK_COPIED, ReadStatusLine(_mod));

        ClickWindowButton(FOLDER_BUTTON);
        DrawFrame();

        Assert.StartsWith("Asking Better Saves to open the folder...", ReadStatusLine(_mod), StringComparison.Ordinal);
    }

    [Fact]
    public void ALongAnswerOfTheHelperIsCutOffBeforeTheButtonForTheLink()
    {
        ReleaseModWithHelper(NEWER_WATCHER_VERSION);
        StartGameWithBackups();
        ClickMenuScreenButton();
        DrawFrame();
        ClickWindowButton(BACK_UP_BUTTON);
        long commandId = _channel.TryReadCommand()?.CommandId ?? 0;

        Announce(backupListRevision: 5, commandId: commandId, commandState: ModCommandState.Failed, commandText: LONG_ANSWER_START + new string('x', LONG_ANSWER_LENGTH));
        AdvanceAndTick();
        DrawFrame();
        ElementText answer = Assert.Single(ReadDrawnTexts(_mod), static text => text.Text.StartsWith(LONG_ANSWER_START, StringComparison.Ordinal));
        Box linkButton = ReadBox(_mod, $"{WINDOW}.{LINK_BUTTON}");

        Assert.True(IsWindowButtonUsable(LINK_BUTTON));
        Assert.InRange(answer.Text.Length, LONG_ANSWER_START.Length, LONG_ANSWER_LENGTH);
        Assert.True(answer.Box.Right < linkButton.X, $"The answer ends at {answer.Box.Right}, and the button starts at {linkButton.X}.");
    }

    [Fact]
    public void ALinkThatCannotBeCopiedIsWrittenOut()
    {
        UserInterfaceScreen screen = new(ModScriptHost.SCREEN_WIDTH, ModScriptHost.SCREEN_HEIGHT, Fonts: null);
        ModScriptHost mod = OpenWindowOnScreen(screen, isInSave: false, workshopId: string.Empty, watcherVersion: TOO_OLD_WATCHER_VERSION);
        mod.Evaluate("Clipboard = nil");

        mod.Evaluate($"{WINDOW}.{LINK_BUTTON}:forceClick()");

        Assert.Contains(LINK_NOT_COPIED, mod.Evaluate("return TestUi.drawFrame()").String, StringComparison.Ordinal);
        Assert.Contains("copying the link failed: ", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);
    }

    [Fact]
    public void AGameThatNoLongerKnowsTheWorkshopPageCostsItsTwoButtonsAndNothingElse()
    {
        ModScriptHost mod = new(_luaDirectoryPath, () => _nowUnixMilliseconds, hasUserInterface: true);
        mod.Evaluate("getModInfoByID = nil");
        mod.EnterMainMenu();
        mod.FrontEndTick();

        Assert.Contains($"{MISSING_START} {STEPS_WITHOUT_A_WORKSHOP_PAGE}", mod.Evaluate("return TestUi.drawFrame()").String, StringComparison.Ordinal);
        Assert.False(mod.Evaluate($"return {WINDOW}.{SETUP_BUTTON}:isVisible()").Boolean);
        Assert.False(mod.Evaluate($"return {WINDOW}.{WORKSHOP_BUTTON}:isVisible()").Boolean);
        Assert.True(mod.Evaluate($"return {WINDOW}.{LINK_BUTTON}:isVisible()").Boolean);
        Assert.Single(mod.ReportedProblems);
    }

    [Fact]
    public void OnAnotherSystemTheWindowSaysThatItNeedsWindowsAndOffersNoSetup()
    {
        _mod.Evaluate("TestUi.isWindows = false");
        _mod.EnterMainMenu();
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.Equal("Better Saves", ReadMenuScreenButtonTitle());

        ClickMenuScreenButton();
        string frame = DrawFrame();

        Assert.Contains("needs Windows", frame, StringComparison.Ordinal);
        Assert.False(IsWindowControlVisible(SETUP_BUTTON));

        _mod.Evaluate($"{WINDOW}:close() TestUi.workshopId = ''");
        ClickMenuScreenButton();
        DrawFrame();

        Assert.False(IsWindowControlVisible(LINK_BUTTON));
    }

    [Fact]
    public void TheLoadScreenOpensTheBackupsOfTheSaveThatIsPickedThere()
    {
        _mod.EnterMainMenu();
        WriteBackupList(revision: 5, Listing(_otherIdentity, minutesAgo: 1), Listing(_workspace.Identity, minutesAgo: 3), Listing(_workspace.Identity, minutesAgo: 6));
        Announce(backupListRevision: 5);
        AdvanceAndTickInMenu();
        DrawFrame();

        // Without a save, none is picked on the Load screen.
        OpenLoadScreen();
        DrawFrame();
        Assert.False(_mod.Evaluate($"return {LOAD_SCREEN}.betterSavesButton:isVisible()").Boolean);

        OpenLoadScreen(_workspace.Identity, _otherIdentity);
        PickOnLoadScreen(_otherIdentity);
        DrawFrame();
        _mod.Evaluate($"{LOAD_SCREEN}.betterSavesButton:forceClick()");
        string frame = DrawFrame();

        Assert.Equal([BackupFileName(minutesAgo: 1)], ReadWindowRows());
        Assert.Contains($"Better Saves: backups of {OTHER_SAVE_NAME}", frame, StringComparison.Ordinal);
        Assert.True(IsWindowControlVisible(SAVE_PICKER));
        Assert.False(IsWindowControlVisible(BACK_UP_BUTTON));

        PickSave(2);
        DrawFrame();

        Assert.Equal([BackupFileName(minutesAgo: 3), BackupFileName(minutesAgo: 6)], ReadWindowRows());

        ClickWindowButton(RESTORE_BUTTON);
        string? question = ReadConfirmationText();

        Assert.NotNull(question);
        Assert.DoesNotContain("main menu", question, StringComparison.Ordinal);
        Assert.Contains("kept as a backup", question, StringComparison.Ordinal);

        AnswerConfirmation(YES);

        Assert.Equal(BackupFileName(minutesAgo: 3), _channel.TryReadCommand()?.BackupFileName);
        Assert.Equal(_workspace.Identity, _channel.TryReadCommand()?.Identity);
    }

    [Fact]
    public void AGameDeletedOnTheLoadScreenIsNotedForTheHelperOnceTheGameHasDeletedIt()
    {
        List<string> deletedFolders = [];
        _mod.OnDeleteSave = folder =>
        {
            Assert.Empty(_channel.TakeDeletedSaves());
            deletedFolders.Add(folder);
        };
        _mod.EnterMainMenu();
        // A second main menu must not make the mod note a game twice.
        _mod.EnterMainMenu();
        OpenLoadScreen(_otherIdentity, _workspace.Identity);
        PickOnLoadScreen(_workspace.Identity);

        AskToDeleteOnLoadScreen();
        AnswerGame(NO);

        Assert.Empty(deletedFolders);
        Assert.Empty(_channel.TakeDeletedSaves());

        AskToDeleteOnLoadScreen();
        AnswerGame(YES);

        Assert.Equal([ToFolder(_workspace.Identity)], deletedFolders);
        Assert.Equal([_workspace.Identity], _channel.TakeDeletedSaves());

        // With the last save the game leaves its Load screen.
        AskToDeleteOnLoadScreen();
        AnswerGame(YES);

        Assert.Equal([_otherIdentity], _channel.TakeDeletedSaves());
        Assert.False(_mod.Evaluate($"return {LOAD_SCREEN}:isVisible()").Boolean);
    }

    [Theory]
    [InlineData(30, 0, 0, "in 30 days")]
    [InlineData(23, 3, 10, "in 23 days 4 hours")]
    [InlineData(22, 23, 10, "in 23 days")]
    [InlineData(1, 0, 10, "in 1 day 1 hour")]
    [InlineData(0, 4, 0, "in 4 hours")]
    [InlineData(0, 0, 1, "in 1 hour")]
    [InlineData(0, 0, 0, "soon")]
    [InlineData(-1, 0, 0, "soon")]
    public void TheWindowSaysHowLongTheBackupsOfADeletedGameStay(int days, int hours, int minutes, string expectedTime)
    {
        OpenWindowInMainMenu(Listing(_workspace.Identity, minutesAgo: 3) with { Absence = DeletedIn(new TimeSpan(days, hours, minutes, 0)) });

        Assert.True(IsDrawnAsWarning($"Game deleted. Its backups will be deleted {expectedTime}."));
        Assert.Equal([$"{_saveKey}  (deleted)"], ReadSavePickerOptions());
        Assert.True(IsWindowButtonUsable(DELETE_BUTTON));
    }

    [Fact]
    public void TheTimeLeftGoesDownWhileTheWindowIsOpen()
    {
        OpenWindowInMainMenu(Listing(_workspace.Identity, minutesAgo: 3) with { Absence = DeletedIn(TimeSpan.FromHours(2)) });
        Assert.Contains("deleted in 2 hours.", DrawFrame(), StringComparison.Ordinal);

        _nowUnixMilliseconds += MILLISECONDS_PER_MINUTE * 61;
        Assert.Contains("deleted in 1 hour.", DrawFrame(), StringComparison.Ordinal);

        _nowUnixMilliseconds += MILLISECONDS_PER_MINUTE * 60;
        Assert.Contains("deleted soon.", DrawFrame(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "deleted", "Game deleted. Its backups stay.")]
    [InlineData(false, "gone", "This save is gone. Its backups stay.")]
    public void BackupsOfAGoneGameThatStayHaveNoCountdownAndCanBeDeletedByHand(bool wasDeletedInGame, string expectedMark, string expectedLine)
    {
        OpenWindowInMainMenu(Listing(_workspace.Identity, minutesAgo: 3) with { Absence = new SaveAbsence(wasDeletedInGame, BackupsDeletedUtc: null) });

        Assert.False(IsDrawnAsWarning(expectedLine));
        Assert.Equal([$"{_saveKey}  ({expectedMark})"], ReadSavePickerOptions());
        Assert.True(IsWindowButtonUsable(DELETE_BUTTON));
    }

    [Fact]
    public void TheWindowOpensOnASaveThatIsThereAndMakesRoomOnlyForTheLineAboutADeletedOne()
    {
        string[] movedControls = [LIST, RESTORE_BUTTON, REPORT_BUTTON, WORKSHOP_BUTTON, FOLDER_BUTTON, CLOSE_BUTTON];
        OpenWindowInMainMenu(
            Listing(_otherIdentity, minutesAgo: 1, PlayerState.Alive, CHARACTER_NAME) with { Absence = DeletedIn(TimeSpan.FromDays(23)) },
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME));

        Assert.Equal([BackupFileName(minutesAgo: 3)], ReadWindowRows());
        Assert.False(IsWindowControlVisible(DELETE_BUTTON));
        Box windowBefore = ReadBox(_mod, WINDOW);
        List<Box> partsBefore = ReadPartsBelowTheLine();

        PickSave(1);
        DrawFrame();

        Assert.Equal([BackupFileName(minutesAgo: 1)], ReadWindowRows());
        Box deleteButton = ReadBox(_mod, $"{WINDOW}.{DELETE_BUTTON}");
        double addedHeight = ReadBox(_mod, WINDOW).Height - windowBefore.Height;
        Assert.True(addedHeight > deleteButton.Height);
        Assert.Equal(partsBefore.ConvertAll(box => box with { Y = box.Y + addedHeight }), ReadPartsBelowTheLine());
        Assert.InRange(deleteButton.Y, ReadBox(_mod, $"{WINDOW}.{SAVE_PICKER}").Bottom, ReadBox(_mod, $"{WINDOW}.{LIST}").Y - deleteButton.Height);

        PickSave(2);
        DrawFrame();

        Assert.False(IsWindowControlVisible(DELETE_BUTTON));
        Assert.Equal(windowBefore, ReadBox(_mod, WINDOW));
        Assert.Equal(partsBefore, ReadPartsBelowTheLine());

        List<Box> ReadPartsBelowTheLine() =>
        [
            .. movedControls.Select(control => ReadBox(_mod, $"{WINDOW}.{control}")),
            .. ReadDrawnTexts(_mod).Where(static text => text.Text is "No picture" or CHARACTER_NAME).Select(static text => text.Box)
        ];
    }

    [Fact]
    public void DeleteNowAsksFirstAndThenLeavesTheWindowWithTheOtherSaves()
    {
        OpenWindowInMainMenu(
            Listing(_otherIdentity, minutesAgo: 1) with { Absence = DeletedIn(TimeSpan.FromDays(23)) },
            Listing(_otherIdentity, minutesAgo: 2),
            Listing(_workspace.Identity, minutesAgo: 3));
        PickSave(1);
        DrawFrame();

        ClickWindowButton(DELETE_BUTTON);

        Assert.Equal("Delete all 2 backups of this game? They go to the Recycle Bin.", ReadConfirmationText());

        AnswerConfirmation(NO);

        Assert.Null(_channel.TryReadCommand());

        ClickWindowButton(DELETE_BUTTON);
        AnswerConfirmation(YES);
        ModCommand? command = _channel.TryReadCommand();

        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.DeleteBackups, command.Kind);
        Assert.Equal(_otherIdentity, command.Identity);
        Assert.Contains("Deleting the backups...", DrawFrame(), StringComparison.Ordinal);
        Assert.False(IsWindowButtonUsable(DELETE_BUTTON));

        WriteBackupList(revision: 6, Listing(_workspace.Identity, minutesAgo: 3));
        Announce(backupListRevision: 6, commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();
        string frame = DrawFrame();

        Assert.Contains("The backups are in the Recycle Bin.", frame, StringComparison.Ordinal);
        Assert.Contains($"Better Saves: backups of {TestWorkspace.SAVE_NAME}", frame, StringComparison.Ordinal);
        Assert.Equal([_saveKey], ReadSavePickerOptions());
        Assert.Equal([BackupFileName(minutesAgo: 3)], ReadWindowRows());
        Assert.False(IsWindowControlVisible(DELETE_BUTTON));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewQuestionTakesThePlaceOfTheOneThatIsStillOpen(bool isDeletionAskedLast)
    {
        OpenWindowInMainMenu(Listing(_workspace.Identity, minutesAgo: 3) with { Absence = DeletedIn(TimeSpan.FromDays(23)) });
        DrawFrame();

        ClickWindowButton(isDeletionAskedLast ? RESTORE_BUTTON : DELETE_BUTTON);
        ClickWindowButton(isDeletionAskedLast ? DELETE_BUTTON : RESTORE_BUTTON);
        string? question = ReadConfirmationText();
        AnswerConfirmation(YES);

        Assert.StartsWith(isDeletionAskedLast ? "Delete the only backup of this game? It goes to the Recycle Bin." : "Go back to the backup from ", question, StringComparison.Ordinal);
        Assert.Equal(isDeletionAskedLast ? ModCommandKind.DeleteBackups : ModCommandKind.Restore, _channel.TryReadCommand()?.Kind);
        Assert.Null(ReadConfirmationText());
    }

    [Fact]
    public void GoingBackToAGameThatIsGoneSaysThatItBringsTheGameBackAndThenTheLineGoes()
    {
        OpenWindowInMainMenu(Listing(_workspace.Identity, minutesAgo: 3) with { Absence = DeletedIn(TimeSpan.FromDays(23)) });
        DrawFrame();

        ClickWindowButton(RESTORE_BUTTON);

        Assert.Contains("This brings the game back.", ReadConfirmationText(), StringComparison.Ordinal);
        Assert.DoesNotContain("kept as a backup", ReadConfirmationText(), StringComparison.Ordinal);

        AnswerConfirmation(YES);
        WriteBackupList(revision: 6, Listing(_workspace.Identity, minutesAgo: 3));
        Announce(backupListRevision: 6, commandId: _channel.TryReadCommand()?.CommandId ?? 0, commandState: ModCommandState.Done);
        AdvanceAndTickInMenu();

        Assert.DoesNotContain("Game deleted", DrawFrame(), StringComparison.Ordinal);
        Assert.Equal([_saveKey], ReadSavePickerOptions());
        Assert.False(IsWindowControlVisible(DELETE_BUTTON));
    }

    [Fact]
    public void InsideASaveNoLineSaysThatItIsGone()
    {
        // The list is from before the save was brought back.
        _mod.StartGame();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3) with { Absence = DeletedIn(TimeSpan.FromDays(23)) });
        Announce(backupListRevision: 5);
        AdvanceAndTick();
        ClickMenuScreenButton();

        Assert.DoesNotContain("Game deleted", DrawFrame(), StringComparison.Ordinal);
        Assert.False(IsWindowControlVisible(DELETE_BUTTON));
    }

    [Fact]
    public void DeleteNowWaitsForAHelperThatRuns()
    {
        OpenWindowInMainMenu(Listing(_workspace.Identity, minutesAgo: 3) with { Absence = DeletedIn(TimeSpan.FromDays(23)) });
        AdvanceAndTickInMenu(HEARTBEAT_LIFETIME_MILLISECONDS);
        DrawFrame();

        Assert.True(IsWindowControlVisible(DELETE_BUTTON));
        Assert.False(IsWindowButtonUsable(DELETE_BUTTON));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGameThatIsBroughtBackIsOnTheMenuAgain(bool wasThereWhenTheMenuWasBuilt)
    {
        if (wasThereWhenTheMenuWasBuilt)
        {
            SetSavesOfGame(_workspace.Identity);
        }
        _mod.EnterMainMenu();
        if (wasThereWhenTheMenuWasBuilt)
        {
            _mod.Evaluate("TestUi.openLoadScreen()");
            AskToDeleteOnLoadScreen();
            AnswerGame(YES);
        }
        BringBack(_workspace.Identity, ModCommandState.Failed);
        Assert.True(_mod.DeleteBackups(_saveKey).WasAsked);
        AnswerCommand(ModCommandState.Done);
        Assert.False(IsLoadOnTheMenu());

        SetSavesOfGame(_workspace.Identity);
        BringBack(_workspace.Identity);

        Assert.True(IsLoadOnTheMenu());
        string menuAfterwards = DescribeMenu();
        _mod.EnterMainMenu();
        Assert.Equal(DescribeMenu(), menuAfterwards);
    }

    [Fact]
    public void AGameThatIsBroughtBackIsListedOnTheOpenLoadScreenAndThePickStays()
    {
        _mod.EnterMainMenu();
        OpenLoadScreen(new SaveIdentity("Survivor", "WestPoint"), _otherIdentity);
        PickOnLoadScreen(_otherIdentity);

        SetSavesOfGame(_workspace.Identity, new SaveIdentity("Survivor", "WestPoint"), _otherIdentity);
        BringBack(_workspace.Identity);

        Assert.Equal([ToFolder(_workspace.Identity), @"Survivor\WestPoint", ToFolder(_otherIdentity)], ReadLoadScreenFolders());
        Assert.Equal(ToFolder(_otherIdentity), ReadPickedFolder());

        // Filling the list reads every save, so it happens once and not in every frame.
        SetSavesOfGame(_otherIdentity);
        AdvanceAndTickInMenu();

        Assert.Equal(3, ReadLoadScreenFolders().Count);
    }

    [Fact]
    public void WhileTheSettingsOfASaveAreOpenTheLoadScreenIsLeftAlone()
    {
        _mod.EnterMainMenu();
        OpenLoadScreen(_otherIdentity);
        _mod.Evaluate($"{LOAD_SCREEN}.listbox:setVisible(false)");

        SetSavesOfGame(_workspace.Identity, _otherIdentity);
        BringBack(_workspace.Identity);

        Assert.Equal([ToFolder(_otherIdentity)], ReadLoadScreenFolders());
    }

    [Fact]
    public void WhileTheGameAsksWhetherToDeleteASaveItsLoadScreenIsLeftAlone()
    {
        _mod.EnterMainMenu();
        OpenLoadScreen(_otherIdentity);
        AskToDeleteOnLoadScreen();

        SetSavesOfGame(_workspace.Identity, _otherIdentity);
        BringBack(_workspace.Identity);

        Assert.Equal([ToFolder(_otherIdentity)], ReadLoadScreenFolders());

        AnswerGame(YES);

        Assert.Equal([_otherIdentity], _channel.TakeDeletedSaves());
    }

    [Fact]
    public void TheDeathScreenOffersTheNewestBackupInWhichTheCharacterIsAlive()
    {
        _mod.StartGame();
        WriteBackupList(revision: 5, Listing(_workspace.Identity, minutesAgo: 3), Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME));
        Announce(backupListRevision: 5);
        AdvanceAndTick();

        _mod.IsPlayerDead = true;
        _mod.RaisePlayerDeath();
        _nowUnixMilliseconds += MILLISECONDS_PER_MINUTE;

        // A backup asked for after the death holds the death.
        WriteBackupList(
            revision: 6,
            Listing(_workspace.Identity, minutesAgo: -1, PlayerState.Dead, CHARACTER_NAME),
            Listing(_workspace.Identity, minutesAgo: 3),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Alive, CHARACTER_NAME));
        Announce(backupListRevision: 6);
        AdvanceAndTick();
        DrawFrame();

        Assert.False(HasOpenButton(DEATH_BUTTON_TITLE));

        _mod.Evaluate("TestUi.showDeathScreenButtons()");
        DrawFrame();

        Assert.True(HasOpenButton(DEATH_BUTTON_TITLE));

        ClickDeathScreenButton();

        Assert.Equal(3, ReadWindowRows().Count);
        Assert.Equal(BackupFileName(minutesAgo: 3), ReadPickedFile());

        // The player starts a new character instead.
        _mod.Evaluate("TestUi.hideDeathScreen()");
        DrawFrame();

        Assert.False(HasOpenButton(DEATH_BUTTON_TITLE));
    }

    [Fact]
    public void SavesThatDoNotLoadTheModAreSwitchedOnWhenThePlayerAsksForIt()
    {
        _mod.Evaluate(
            """
            TestUi.saves = {
                { folder = "Sandbox/WithoutTheMod", gameMode = "Sandbox", hasModList = true, isModActive = false },
                { folder = "Sandbox/WithTheMod", gameMode = "Sandbox", hasModList = true, isModActive = true },
                { folder = "Multiplayer/OnAServer", gameMode = "Multiplayer", hasModList = true, isModActive = false },
                { folder = "Sandbox/FromBeforeModLists", gameMode = "Sandbox", hasModList = false, isModActive = false },
            }
            """);
        _mod.EnterMainMenu();
        Announce();
        AdvanceAndTickInMenu();

        ClickMenuScreenButton();
        string frame = DrawFrame();

        Assert.Contains("switched off in 1 of your saves", frame, StringComparison.Ordinal);
        Assert.True(IsWindowButtonUsable(SWITCH_ON_BUTTON));
        Assert.Equal(0, _mod.Evaluate("return #TestUi.savefileWrites").Number);

        ClickWindowButton(SWITCH_ON_BUTTON);
        frame = DrawFrame();

        Assert.Equal("Sandbox/WithoutTheMod|WriteModsDotTxt|BetterSaves", _mod.Evaluate("return table.concat(TestUi.savefileWrites, ';')").String);
        Assert.Contains("switched on in 1 more of your saves", frame, StringComparison.Ordinal);
        Assert.False(IsWindowControlVisible(SWITCH_ON_BUTTON));
    }

    [Fact]
    public void AScreenOfTheGameThatHasChangedCostsAButtonAndNothingElse()
    {
        // A game update has renamed the corner buttons of the menu and rebuilt the Load screen.
        _mod.Evaluate(
            """
            MainScreen.instance.reportBug = nil
            MainScreen.instance.termsOfService = nil
            MainScreen.instance.modListDetail = nil
            MainScreen.instance.loadScreen.deleteButton = nil
            LoadGameScreen = nil
            """);

        _mod.EnterMainMenu();
        Announce();
        AdvanceAndTickInMenu();
        DrawFrame();

        Assert.False(_mod.Evaluate("return MainScreen.instance.betterSavesButton ~= nil").Boolean);
        Assert.False(_mod.Evaluate("return MainScreen.instance.loadScreen.betterSavesButton ~= nil").Boolean);

        Assert.Equal("protected", _mod.GetHealth());
    }

    private void StartGameWithBackups()
    {
        _mod.StartGame();
        WriteBackupList(
            revision: 5,
            Listing(_otherIdentity, minutesAgo: 1),
            Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:40"),
            Listing(_workspace.Identity, minutesAgo: 6, PlayerState.Dead, CHARACTER_NAME));
        Announce(backupListRevision: 5);
        AdvanceAndTick();
    }

    private void OpenWindowInMainMenu(params BackupListing[] listings)
    {
        _mod.EnterMainMenu();
        WriteBackupList(revision: 5, listings);
        Announce(backupListRevision: 5);
        AdvanceAndTickInMenu();
        ClickMenuScreenButton();
        DrawFrame();
    }

    /// <summary>
    /// Counts from the next look of the mod at the list, which is when the window opens.
    /// </summary>
    private SaveAbsence DeletedIn(TimeSpan timeLeft) =>
        new(WasDeletedInGame: true, DateTimeOffset.FromUnixTimeMilliseconds(_nowUnixMilliseconds + POLL_STEP_MILLISECONDS) + timeLeft);

    /// <summary>
    /// Fails when the text is not drawn exactly once.
    /// </summary>
    private bool IsDrawnAsWarning(string text) => _mod.Evaluate(
        $$"""
        local warnings = {}
        for _, drawing in ipairs(TestUi.drawings) do
            if drawing.text == "{{text}}" then
                warnings[#warnings + 1] = drawing.red == 1 and drawing.green == 0.6 and drawing.blue == 0.3
            end
        end
        assert(#warnings == 1, "drawn " .. #warnings .. " times")
        return warnings[1]
        """).Boolean;

    private void PickSave(int optionNumber) => _mod.Evaluate($"{WINDOW}.{SAVE_PICKER}:pick({optionNumber})");

    private List<string> ReadSavePickerOptions() => ReadLines($"{WINDOW}.{SAVE_PICKER}.options", "text");

    /// <summary>
    /// As the game names a save in its own list.
    /// </summary>
    private static string ToFolder(SaveIdentity identity) => $@"{identity.GameMode}\{identity.SaveName}";

    private void SetSavesOfGame(params SaveIdentity[] identities)
    {
        IEnumerable<string> saves = identities.Select(static identity => $$"""{ folder = [[{{ToFolder(identity)}}]], gameMode = "{{identity.GameMode}}", hasModList = true, isModActive = true }""");
        _mod.Evaluate($$"""TestUi.saves = { {{string.Join(", ", saves)}} }""");
    }

    private void OpenLoadScreen(params SaveIdentity[] identities)
    {
        SetSavesOfGame(identities);
        _mod.Evaluate("TestUi.openLoadScreen()");
    }

    private void PickOnLoadScreen(SaveIdentity identity) => _mod.Evaluate($"TestUi.pickSaveOnLoadScreen([[{ToFolder(identity)}]])");

    private void AskToDeleteOnLoadScreen() => _mod.Evaluate($"{LOAD_SCREEN}.deleteButton:forceClick()");

    private void AnswerGame(string buttonName) => _mod.Evaluate($"TestUi.findOpen('{GAME_QUESTION}'):answer('{buttonName}')");

    private List<string> ReadLoadScreenFolders() => ReadLines($"{LOAD_SCREEN}.listbox.items", "text");

    private string ReadPickedFolder() => _mod.Evaluate($"return {LOAD_SCREEN}.listbox.items[{LOAD_SCREEN}.listbox.selected].text").String;

    private bool IsLoadOnTheMenu() => _mod.Evaluate("return MainScreen.instance.loadOption:isVisible()").Boolean;

    private string DescribeMenu() => string.Join(' ', [.. ReadLines("MainScreen.instance.bottomPanel.children", "y"), _mod.Evaluate("return MainScreen.instance.bottomPanel.height").Number]);

    private void BringBack(SaveIdentity identity, ModCommandState answer = ModCommandState.Done)
    {
        Assert.True(_mod.Restore(identity.ToString(), BackupFileName(minutesAgo: 3)).WasAsked);
        AnswerCommand(answer);
    }

    private void AnswerCommand(ModCommandState commandState)
    {
        Announce(commandId: _channel.TryReadCommand()?.CommandId ?? 0, commandState: commandState);
        AdvanceAndTickInMenu();
    }

    private List<string> ReadLines(string list, string fieldName) =>
    [
        .. _mod.Evaluate(
            $$"""
            local lines = {}
            for index, item in ipairs({{list}}) do
                lines[index] = tostring(item.{{fieldName}})
            end
            return table.concat(lines, "\n")
            """).String.Split('\n', StringSplitOptions.RemoveEmptyEntries)
    ];

    private string DrawFrame() => _mod.Evaluate("return TestUi.drawFrame()").String;

    private static string ReadStatusLine(ModScriptHost mod) => mod.Evaluate($"return ({WINDOW}:findStatus())").String;

    private void ClickMenuScreenButton() => _mod.Evaluate("MainScreen.instance.betterSavesButton:forceClick()");

    private string ReadMenuScreenButtonTitle() => _mod.Evaluate("return MainScreen.instance.betterSavesButton.title").String;

    private ButtonLook ReadMenuScreenButtonLook()
    {
        bool isWarning = _mod.Evaluate(
            $$"""
            local text, border = {{MENU_BUTTON}}.textColor, {{MENU_BUTTON}}.borderColor
            assert(text.r == border.r and text.g == border.g and text.b == border.b and text.a == border.a, "the text and the border differ")
            return text.r == 1 and text.g == 0.6 and text.b == 0.3 and text.a == 1
            """).Boolean;
        return new ButtonLook(ReadMenuScreenButtonTitle(), isWarning);
    }

    private string ReadMenuScreenButtonColor() => _mod.Evaluate($"local color = {MENU_BUTTON}.textColor return table.concat({{ color.r, color.g, color.b, color.a }}, ' ')").String;

    private string ReadSetupButtonTitle() => _mod.Evaluate($"return {WINDOW}.{SETUP_BUTTON}.title").String;

    private List<string> ReadWindowRows()
    {
        string rows = _mod.Evaluate(
            $$"""
            local files = {}
            for _, row in ipairs(BetterSavesWindow.instance.list.items) do
                files[#files + 1] = row.item.file
            end
            return table.concat(files, "{{ROW_SEPARATOR}}")
            """).String;

        return [.. rows.Split(ROW_SEPARATOR, StringSplitOptions.RemoveEmptyEntries)];
    }

    private void PickWindowRow(int rowNumber) => _mod.Evaluate($"BetterSavesWindow.instance.list.selected = {rowNumber}");

    private string ReadPickedFile() => _mod.Evaluate("return BetterSavesWindow.instance:getPickedBackup().file").String;

    private bool IsWindowRowInView(int rowNumber) => _mod.Evaluate(
        $$"""
        local list = {{WINDOW}}.{{LIST}}
        local top = list.yScroll + ({{rowNumber}} - 1) * list.itemheight
        return top >= 0 and top + list.itemheight <= list.height
        """).Boolean;

    private string ReadDrawnColor(string drawnText) => _mod.Evaluate(
        $$"""
        for _, drawing in ipairs(TestUi.drawings) do
            if drawing.kind == "text" and drawing.text == "{{drawnText}}" then
                return table.concat({ drawing.red, drawing.green, drawing.blue }, " ")
            end
        end
        error("Nothing drew the text {{drawnText}}")
        """).String;

    private void DieAndOpenTheWindow()
    {
        _mod.IsPlayerDead = true;
        _mod.RaisePlayerDeath();
        _nowUnixMilliseconds += MILLISECONDS_PER_MINUTE;
        DrawFrame();
        _mod.Evaluate("TestUi.showDeathScreenButtons()");
        DrawFrame();
        ClickDeathScreenButton();
    }

    private void ClickDeathScreenButton()
    {
        _mod.Evaluate($"TestUi.findOpenButton('{DEATH_BUTTON_TITLE}'):forceClick()");
        DrawFrame();
    }

    private void ClickWindowButton(string buttonName) => _mod.Evaluate($"BetterSavesWindow.instance.{buttonName}:forceClick()");

    private bool IsWindowControlVisible(string controlName) => _mod.Evaluate($"return BetterSavesWindow.instance.{controlName}:isVisible()").Boolean;

    private double ReadButtonLeft(string buttonName) => _mod.Evaluate($"return BetterSavesWindow.instance.{buttonName}.x").Number;

    private double ReadButtonRight(string buttonName) =>
        _mod.Evaluate($"local button = BetterSavesWindow.instance.{buttonName} return button.x + button.width").Number;

    private bool IsWindowButtonUsable(string buttonName) =>
        _mod.Evaluate($"local button = BetterSavesWindow.instance.{buttonName} return button:isVisible() and button:isEnabled()").Boolean;

    private static string ReadPublicWorkshopId()
    {
        string textFilePath = Path.Combine(AppContext.BaseDirectory, PLAYER_TEXT_DIRECTORY_NAME, WORKSHOP_TEXT_FILE_NAME);

        return File.ReadLines(textFilePath).Single(static line => line.StartsWith(WORKSHOP_ID_KEY, StringComparison.Ordinal))[WORKSHOP_ID_KEY.Length..];
    }

    private List<string> ReadOpenedPages() => ReadPages("openedPages");

    private List<string> ReadPages(string listName) =>
    [
        .. _mod.Evaluate($"return table.concat(TestUi.{listName}, '\\n')").String.Split('\n', StringSplitOptions.RemoveEmptyEntries)
    ];

    private string ReadClipboard() => _mod.Evaluate("return TestUi.clipboardText").String;

    private bool HasOpenButton(string title) => _mod.Evaluate($"return TestUi.findOpenButton('{title}') ~= nil").Boolean;

    private bool IsWindowOpen() => _mod.Evaluate("return BetterSavesWindow.instance ~= nil").Boolean;

    private string? ReadConfirmationText() =>
        _mod.Evaluate($"local dialog = TestUi.findOpen('{MOD_QUESTION}') return dialog and dialog.text or nil") is { Type: MoonSharp.Interpreter.DataType.String } text ? text.String : null;

    private void AnswerConfirmation(string buttonName) => _mod.Evaluate($"TestUi.findOpen('{MOD_QUESTION}'):answer('{buttonName}')");

    private void ReleaseModWithHelper(string helperVersion) => _mod.ModDirectoryPath = WriteReleasedMod(helperVersion);

    private string WriteReleasedMod(string helperVersion)
    {
        string modDirectoryPath = Path.Combine(_workspace.RootPath, MOD_DIRECTORY_NAME);
        string releaseFilePath = Path.Combine(modDirectoryPath, RELEASE_FILE_PATH);

        Directory.CreateDirectory(Path.GetDirectoryName(releaseFilePath) ?? modDirectoryPath);
        File.WriteAllText(releaseFilePath, $"helperVersion={helperVersion}\nhelperSha256={RELEASE_FINGERPRINT}\nrepository=someone/some-repository\n");
        return modDirectoryPath;
    }

    private void Announce(
        long backupListRevision = 0,
        long commandId = 0,
        ModCommandState commandState = ModCommandState.None,
        string watcherVersion = REQUIRED_WATCHER_VERSION,
        int? commandProgressPercent = null,
        HelperUpdateState updateState = HelperUpdateState.None,
        string commandText = "",
        bool isStopped = false,
        bool isUpdatedByHand = false)
    {
        bool wasWritten = _channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = watcherVersion,
            HeartbeatUnixMilliseconds = _nowUnixMilliseconds,
            IsStopped = isStopped,
            Settings = new BetterSavesOptions { UpdateAutomatically = !isUpdatedByHand },
            BackupListRevision = backupListRevision,
            CommandId = commandId,
            CommandState = commandState,
            CommandText = commandText,
            CommandProgressPercent = commandProgressPercent,
            UpdateState = updateState
        });

        Assert.True(wasWritten);
    }

    private string WritePicture(string pictureFileName)
    {
        string picturesDirectoryPath = Path.Combine(_workspace.Paths.ModChannelDirectoryPath, "pictures");
        Directory.CreateDirectory(picturesDirectoryPath);
        File.WriteAllBytes(Path.Combine(picturesDirectoryPath, pictureFileName), [1, 2, 3, 4]);
        return pictureFileName;
    }

    private List<string> ReadDrawnPictures() =>
    [
        .. _mod.Evaluate("return table.concat(TestUi.drawnPictures, '\\n')").String.Split('\n', StringSplitOptions.RemoveEmptyEntries)
    ];

    private List<string> ReadDrawingOrder() =>
    [
        .. _mod.Evaluate(
            """
            local names = {}
            for index, drawing in ipairs(TestUi.drawings) do
                names[index] = drawing.text or (drawing.ownerType .. " " .. drawing.kind)
            end
            return table.concat(names, "\n")
            """).String.Split('\n')
    ];

    /// <summary>
    /// Picks the row first, and returns null when no such line is drawn for it.
    /// </summary>
    private string? ReadPictureOlderLine(int rowNumber)
    {
        PickWindowRow(rowNumber);
        DrawFrame();
        return ReadDrawnTexts(_mod).SingleOrDefault(IsPictureOlderLine)?.Text;
    }

    private static bool IsPictureOlderLine(ElementText text) => text.Text.StartsWith(PICTURE_OLDER_PREFIX, StringComparison.Ordinal);

    private static bool IsStripOf(Box box, Box picture) => box.X == picture.X && box.Width == picture.Width && box.Bottom == picture.Bottom;

    private BackupListing ListingWithPicture(int minutesAgo, TimeSpan pictureOlderBy, string pictureFileName)
    {
        BackupListing listing = Listing(_workspace.Identity, minutesAgo, PlayerState.Alive, CHARACTER_NAME, "1993-07-21 09:40");
        return listing with
        {
            Picture = new SavePicture(listing.CreatedUtc - pictureOlderBy, PICTURE_LENGTH_BYTES),
            PictureFileName = WritePicture(pictureFileName)
        };
    }

    private List<DrawnRect> ReadDrawnRects() =>
    [
        .. _mod.Evaluate("return TestUi.describeDrawnRects()").String
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Split(','))
            .Select(static parts => new DrawnRect(double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture), double.Parse(parts[2], CultureInfo.InvariantCulture), double.Parse(parts[3], CultureInfo.InvariantCulture)))
    ];

    private sealed record DrawnRect(double X, double Y, double Width, double Height);

    private sealed record ButtonLook(string Title, bool IsWarning);

    private void AssertWindowFits(UserInterfaceScreen screen, GameTranslation? translation = null)
    {
        (bool isInSave, SaveAbsence? absence, string place)[] places =
        [
            (true, null, "in a save"),
            (false, null, "in the main menu"),
            (false, DeletedIn(new TimeSpan(28, 23, 0, 0)), "in the main menu with a deleted game")
        ];

        foreach ((bool isInSave, SaveAbsence? absence, string place) in places)
        {
            ModScriptHost mod = OpenWindowOnScreen(screen, isInSave, absence: absence, translation: translation);
            Box window = ReadBox(mod, WINDOW);
            double margin = ReadBox(mod, $"{WINDOW}.{LIST}").X - window.X;
            Box insideMargins = new(window.X + margin, window.Y + margin, window.Width - margin * 2, window.Height - margin * 2);
            List<Box> shownControls = [.. WINDOW_CONTROLS.Where(control => mod.Evaluate($"return {WINDOW}.{control}:isVisible()").Boolean).Select(control => ReadBox(mod, $"{WINDOW}.{control}"))];

            Assert.True(new Box(0, 0, screen.Width, screen.Height).Contains(window), $"{place}: the window {window} is not all on the screen.");
            Assert.InRange(mod.Evaluate($"return {WINDOW}.layout.pictureSide").Number, PICTURE_MINIMUM_SIDE, double.MaxValue);
            Assert.All(shownControls, control => Assert.True(insideMargins.Contains(control), $"{place}: the control at {control} is outside the margins of the window {insideMargins}."));
            Assert.All(shownControls, control => Assert.False(shownControls.Exists(other => !ReferenceEquals(other, control) && other.Overlaps(control)), $"{place}: the control at {control} runs into another one."));
            Assert.All(
                ReadButtons(mod, WINDOW).Concat(ReadButtons(mod, "MainScreen.instance")),
                button => Assert.True(button.TitleWidth + MENU_BUTTON_TITLE_PADDING <= button.Width, $"{place}: \"{button.Title}\" is wider than its button."));

            List<ElementText> texts = ReadDrawnTexts(mod);
            string deletedLine = mod.Evaluate(
                """
                local count, fill, texts = BetterSavesText.count, BetterSavesText.fill, BetterSavesText.TEXT
                return fill(texts.DELETED_IN, fill(texts.LEFT_BOTH, count("LEFT_DAYS", 28), count("LEFT_HOURS", 23)))
                """).String;
            Assert.Equal(absence is not null, texts.Exists(text => text.Text == deletedLine));
            Assert.True(window.IsOnWholeDots, $"{place}: the window stands between dots, at {window}.");
            Assert.All(texts, text => Assert.True(text.Box.IsOnWholeDots, $"{place}: \"{text.Text}\" stands between dots, at {text.Box}."));

            List<ElementText> rowTexts = [.. texts.Where(static text => text.OwnerType == LIST_TYPE)];
            foreach (ElementText text in texts.Where(static text => text.OwnerType != LIST_TYPE))
            {
                Assert.True(insideMargins.Contains(text.Box), $"{place}: \"{text.Text}\" at {text.Box} is outside the margins of the window {insideMargins}.");
                Assert.False(shownControls.Exists(control => control.Overlaps(text.Box)), $"{place}: \"{text.Text}\" at {text.Box} runs into a button or the list.");
            }

            foreach (ElementText text in rowTexts)
            {
                // On the right the list keeps two margins free for its scroll bar.
                Box rowRoom = text.Owner with { Width = text.Owner.Width - margin * 2 };
                Assert.True(text.Box.X >= rowRoom.X - Box.TOLERANCE && text.Box.Right <= rowRoom.Right + Box.TOLERANCE, $"{place}: \"{text.Text}\" at {text.Box} is outside its row {rowRoom}.");
            }
            for (int first = 0; first < rowTexts.Count; first++)
            {
                for (int second = first + 1; second < rowTexts.Count; second++)
                {
                    Box firstBox = rowTexts[first].Box;
                    Box secondBox = rowTexts[second].Box;
                    bool isSideBySide = firstBox.Y < secondBox.Bottom && secondBox.Y < firstBox.Bottom;
                    double gap = Math.Max(secondBox.X - firstBox.Right, firstBox.X - secondBox.Right);
                    Assert.True(!isSideBySide || gap >= margin - Box.TOLERANCE, $"{place}: \"{rowTexts[first].Text}\" and \"{rowTexts[second].Text}\" are {gap} dots apart.");
                }
            }

            Assert.Empty(mod.ReportedProblems);
        }
    }

    /// <summary>
    /// Lets the mod look at what the helper said last, in the marked language.
    /// </summary>
    private void AssertShowsNoEnglish(ModScriptHost mod)
    {
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        mod.Tick();
        mod.FrontEndTick();
        mod.Evaluate("TestUi.drawFrame()");

        Assert.All(ReadDrawnTexts(mod), static text => AssertIsMarked(text.Text));
        Assert.All(ReadButtons(mod, WINDOW), static button => AssertIsMarked($"{button.Title} {button.Tooltip}"));
        AssertIsMarked(mod.Evaluate($"return {MENU_BUTTON}.title").String);
    }

    /// <summary>
    /// Outside of the marks may stand only names, of which a long one can be cut off, and the game's sign for a new line.
    /// </summary>
    private static void AssertIsMarked(string text)
    {
        string[] names = [MENU_BUTTON_TITLE, CHARACTER_NAME, TestWorkspace.SAVE_NAME, TestWorkspace.GAME_MODE];
        string rest = GameTranslation.RemoveMarkedTexts(text).Replace("<LINE>", string.Empty, StringComparison.Ordinal);
        string restWithoutNames = names.Aggregate(rest, static (current, name) => current.Replace(name, string.Empty, StringComparison.Ordinal));

        Assert.True(
            LONG_CHARACTER_NAME.StartsWith(rest.TrimEnd('.'), StringComparison.Ordinal) || !restWithoutNames.Any(char.IsLetter),
            $"\"{rest}\" is in English in every language, in: {text}");
    }

    private void AssertNoStatusLineIsCutOff(UserInterfaceScreen screen, GameTranslation? translation = null)
    {
        (string? workshopId, string? releasedHelperVersion, string oldHelperIsOffKey)[] copies =
        [
            (null, NEWER_WATCHER_VERSION, "PRESS_INSTALL_AGAIN"),
            (string.Empty, NEWER_WATCHER_VERSION, "GET_HELPER_AGAIN"),
            (string.Empty, null, "GET_HELPER_AGAIN")
        ];

        foreach ((string? workshopId, string? releasedHelperVersion, string oldHelperIsOffKey) in copies)
        {
            ModScriptHost mod = OpenWindowOnScreen(screen, isInSave: false, workshopId, releasedHelperVersion: releasedHelperVersion, translation: translation);
            string active = FindText("ACTIVE");
            string reportCopied = FindText(workshopId is null ? "REPORT_COPIED" : "REPORT_COPIED_FOR_GITHUB");

            foreach (string watcherVersion in new[] { REQUIRED_WATCHER_VERSION, TOO_OLD_WATCHER_VERSION })
            {
                foreach (HelperUpdateState updateState in Enum.GetValues<HelperUpdateState>())
                {
                    Announce(backupListRevision: 5, watcherVersion: watcherVersion, updateState: updateState);
                    AssertStatusLineIsWhole(mod, watcherVersion == REQUIRED_WATCHER_VERSION ? active : string.Empty);
                }
            }

            Announce(backupListRevision: 5, isStopped: true);
            AssertStatusLineIsWhole(mod, DescribeOff(oldHelperIsOffKey));
            Announce(backupListRevision: 5, watcherVersion: WATCHER_VERSION_WITH_START_ENTRY, isStopped: true);
            AssertStatusLineIsWhole(mod, DescribeOff("HOW_TO_START"));

            mod.Evaluate($"{WINDOW}.{REPORT_BUTTON}:forceClick()");
            AssertStatusLineIsWhole(mod, reportCopied);

            // A helper that the player has to update shows the button for the link in both kinds of copies.
            Announce(backupListRevision: 5, watcherVersion: TOO_OLD_WATCHER_VERSION);
            AssertStatusLineIsWhole(mod, reportCopied);
            mod.Evaluate($"{WINDOW}.{LINK_BUTTON}:forceClick()");
            AssertStatusLineIsWhole(mod, FindText("LINK_COPIED"));
            Assert.Empty(mod.ReportedProblems);

            mod.Evaluate("Clipboard = nil");
            mod.Evaluate($"{WINDOW}.{LINK_BUTTON}:forceClick()");
            AssertStatusLineIsWhole(mod, FindText("LINK_NOT_COPIED").Split('%')[0]);

            string FindText(string key) => mod.Evaluate($"return BetterSavesText.TEXT.{key}").String;

            string DescribeOff(string wayBackKey) =>
                mod.Evaluate($"local texts = BetterSavesText.TEXT return BetterSavesText.fill(texts.TITLE_AND_LINE, texts.OFF_TITLE, texts.{wayBackKey})").String;
        }
    }

    private void AssertStatusLineIsWhole(ModScriptHost mod, string expectedStart)
    {
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        mod.FrontEndTick();
        mod.Evaluate("TestUi.drawFrame()");

        string statusText = ReadStatusLine(mod);
        ElementText line = Assert.Single(ReadDrawnTexts(mod), text => text.Text == statusText);

        Assert.StartsWith(expectedStart, statusText, StringComparison.Ordinal);
        Assert.True(ReadBox(mod, WINDOW).Contains(line.Box), $"\"{line.Text}\" at {line.Box} is outside the window.");
    }

    /// <summary>
    /// Returns what the window draws outside its list, and where its right margin begins.
    /// </summary>
    private (List<ElementText> Texts, double RightEnd) DrawWidestTexts(string textSize, int screenWidth, int screenHeight)
    {
        GameFonts fonts = InstalledGame.ReadFonts(textSize) ?? throw new InvalidOperationException("The game was not found.");
        BackupListing[] olderListings = [.. Enumerable.Range(10_000, BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE - LISTINGS_ON_A_SCREEN).Select(minutesAgo => Listing(_workspace.Identity, minutesAgo))];
        ModScriptHost mod = OpenWindowOnScreen(new UserInterfaceScreen(screenWidth, screenHeight, fonts), isInSave: true, olderListings: olderListings);
        mod.Evaluate($"{WINDOW}.{LIST}.selected = 2");
        mod.Evaluate("TestUi.drawFrame()");
        Assert.Empty(mod.ReportedProblems);

        Box window = ReadBox(mod, WINDOW);
        double margin = ReadBox(mod, $"{WINDOW}.{LIST}").X - window.X;
        return ([.. ReadDrawnTexts(mod).Where(static text => text.OwnerType != LIST_TYPE)], window.Right - margin);
    }

    private ModScriptHost OpenWindowOnScreen(
        UserInterfaceScreen screen,
        bool isInSave,
        string? workshopId = null,
        string watcherVersion = REQUIRED_WATCHER_VERSION,
        string? releasedHelperVersion = null,
        SaveAbsence? absence = null,
        BackupListing[]? olderListings = null,
        GameTranslation? translation = null)
    {
        ModScriptHost mod = new(_luaDirectoryPath, () => _nowUnixMilliseconds, hasUserInterface: true, screen: screen, translation: translation);
        if (workshopId is not null)
        {
            mod.Evaluate($"TestUi.workshopId = '{workshopId}'");
        }
        if (releasedHelperVersion is not null)
        {
            mod.ModDirectoryPath = WriteReleasedMod(releasedHelperVersion);
        }
        WriteBackupList(
            revision: 5,
            [
                OfSize(Listing(_workspace.Identity, minutesAgo: 3, PlayerState.Dead, $"{LONG_CHARACTER_NAME} {WIDEST_FACTS}", "1993-09-28 23:59"), megabytes: 999) with { Absence = absence },
                AsSafetyCopy(Listing(_workspace.Identity, minutesAgo: 59, PlayerState.Alive, $"{CHARACTER_NAME} {WIDEST_FACTS}", "1993-09-28 23:59", CharacterInfection.Hidden)),
                Listing(_workspace.Identity, minutesAgo: 600, PlayerState.Dead, CHARACTER_NAME),
                Listing(_workspace.Identity, minutesAgo: 9_000),
                .. olderListings ?? []
            ]);

        if (isInSave)
        {
            mod.StartGame();
            Announce(backupListRevision: 5, watcherVersion: watcherVersion);
            _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
            mod.Tick();
        }
        else
        {
            // Two saves do not load the mod, so the window has its line about them.
            mod.Evaluate(
                """
                TestUi.saves = {
                    { folder = "Sandbox/Riverside", gameMode = "Sandbox", hasModList = true, isModActive = false },
                    { folder = "Survivor/West Point", gameMode = "Survivor", hasModList = true, isModActive = false },
                }
                """);
            mod.EnterMainMenu();
            Announce(backupListRevision: 5, watcherVersion: watcherVersion);
            _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
            mod.FrontEndTick();
        }

        mod.Evaluate("MainScreen.instance.betterSavesButton:forceClick()");
        mod.Evaluate("TestUi.drawFrame()");
        return mod;
    }

    /// <summary>
    /// Its row has the longest text on the right.
    /// </summary>
    private static BackupListing AsSafetyCopy(BackupListing listing) =>
        listing with { Backup = listing.Backup with { Kind = BackupKind.PreRestore } };

    private static BackupListing OfSize(BackupListing listing, double megabytes) =>
        listing with { Backup = listing.Backup with { SizeBytes = (long)(megabytes * BYTES_PER_MEGABYTE) } };

    private void WriteBackupList(long revision, params BackupListing[] listings) =>
        Assert.True(_channel.TryWriteBackupList(revision, listings, TimeZoneInfo.Utc));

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
