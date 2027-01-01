using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Scripts;
using BetterSaves.Storage;
using static BetterSaves.Tests.GameIntegration.ElementReader;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModReminderTests : IDisposable
{
    private const string LUA_DIRECTORY_NAME = "Lua";
    // The first helper with the entry in the Start menu, and the last one without it.
    private const string WATCHER_VERSION = "1.0.1";
    private const string WATCHER_VERSION_WITHOUT_START_ENTRY = "1.0.0";
    private const string PROTECTED_HEALTH = "protected";
    private const string MISSING_HEALTH = "missing";

    private const string OFF_TITLE = "Better Saves is off";
    private const string NOT_SET_UP_TITLE = "Better Saves is not set up";
    private const string SAVE_LINE = "This game gets no backups.";
    private const string START_ENTRY_LINE = "Open Better Saves - Start in the Windows Start menu.";
    private const string WINDOW_LINE = "Open Better Saves in the pause menu.";
    private const string OFF_CARD = $"{OFF_TITLE}\nYour games get no backups.\n{START_ENTRY_LINE}\nHide";
    private const string OFF_CARD_WITHOUT_START_ENTRY = $"{OFF_TITLE}\nYour games get no backups.\nPress the button below.\nHide";
    private const string ON_CARD = "Better Saves is on\nIt backs up your games while you play.";

    private const string NEWER_VERSION = "1.1.0";
    private const string EVEN_NEWER_VERSION = "1.2.0";
    private const string NEWS_TITLE = $"Better Saves helper v{NEWER_VERSION} is available";
    private const string NEWS_CARD = $"{NEWS_TITLE}\nPress the button below.\nHide";
    private const string EVEN_NEWER_NEWS_TITLE = $"Better Saves helper v{EVEN_NEWER_VERSION} is available";
    private const string EVEN_NEWER_NEWS_CARD = $"{EVEN_NEWER_NEWS_TITLE}\nPress the button below.\nHide";
    private const string MOD_DIRECTORY_NAME = "WorkshopMod";
    private const string RELEASE_FILE_PATH = "common/Setup/release.txt";
    private const string RELEASE_FINGERPRINT = "3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4";
    private const string RELEASE_REPOSITORY = "someone/some-repository";
    private const string NEWS_FILE_NAME = "update.txt";

    // The colors of the titles in BetterSavesReminder.lua and BetterSavesUpdate.lua.
    private const string WARNING_COLOR = "1 0.6 0.3";
    private const string NEWS_COLOR = "0.6 0.8 1";

    // The names of the two pictures in BetterSavesReminder.lua.
    private const string RESTING_SPIFFO = "RESTING_SPIFFO";
    private const string PACKING_SPIFFO = "PACKING_SPIFFO";

    private const string CARD = "BetterSavesReminderCard.instance";
    private const string CARD_TYPE = "BetterSavesReminderCard";
    private const string RATING_CARD_TYPE = "BetterSavesRatingCard";
    private const string MENU_BUTTON = "MainScreen.instance.betterSavesButton";
    private const string RATING_FILE_NAME = "rating.txt";
    private const string DUE_RATING = "protocol=1\nisDue=1\nend=1\n";
    private const string SMALL_FONT = "Small";
    private const string MEDIUM_FONT = "Medium";
    private const int BORDER_SPACING = 10;

    // The game's version line, as ISVersionWaterMark.lua places it.
    private const double VERSION_LINE_BOTTOM_MARGIN = 15;
    private const double VERSION_LINE_RIGHT_MARGIN = 14;

    // The game's setting for the largest moodles, and how tall it draws them.
    private const int LARGEST_MOODLE_SIZE_OPTION = 6;
    private const double LARGEST_MOODLE_SIZE = 128;

    private const double BACKGROUND_OPACITY = 0.85;
    private const double TOLERANCE = 0.001;

    // The mod looks at the helper's file and at its health this often.
    private static readonly TimeSpan LOOK_INTERVAL = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SIGN_DELAY = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SIGN_TIME = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SIGN_REPEAT = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FIRST_ANSWER_WAIT = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan HEARTBEAT_INTERVAL = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan HEARTBEAT_LIFETIME = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ON_CARD_TIME = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ONE_DAY = TimeSpan.FromDays(1);
    private static readonly TimeSpan NEWS_SIGN_TIME = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan NEWS_SIGN_PAUSE = TimeSpan.FromHours(12);
    // So long a helper that updates itself has time to begin.
    private static readonly TimeSpan UPDATE_START_TIME = TimeSpan.FromSeconds(10);

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private ModScriptHost _mod;
    private DateTimeOffset _now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private bool _isHelperRunning;
    private bool _isHelperUpdatedByHand;
    private HelperUpdateState _updateState;

    public static TheoryData<string> Languages => new(GameTranslation.Languages);

    public ModReminderTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _mod = LoadScripts();
    }

    public void Dispose()
    {
        try
        {
            // The mod catches its own failures, so a test would pass over them without this.
            Assert.True(_mod.ReportedProblems.Count == 0, string.Join('\n', _mod.ReportedProblems));
        }
        finally
        {
            _workspace.Dispose();
        }
    }

    [Theory]
    [InlineData(WATCHER_VERSION, OFF_TITLE, START_ENTRY_LINE)]
    [InlineData(WATCHER_VERSION_WITHOUT_START_ENTRY, OFF_TITLE, WINDOW_LINE)]
    [InlineData(null, NOT_SET_UP_TITLE, WINDOW_LINE)]
    public void ASaveThatGetsNoBackupsHasASignForFifteenSecondsEveryTenMinutes(string? watcherVersion, string expectedTitle, string expectedWayBack)
    {
        if (watcherVersion is not null)
        {
            StopHelper(watcherVersion);
        }
        _mod.StartGame();
        // The first look starts the wait.
        Play(LOOK_INTERVAL);

        Play(SIGN_DELAY - LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.Equal([expectedTitle, SAVE_LINE, expectedWayBack], ReadSign());

        Play(SIGN_TIME - LOOK_INTERVAL);
        Assert.NotEmpty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(SIGN_REPEAT - SIGN_TIME - LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.Equal([expectedTitle, SAVE_LINE, expectedWayBack], ReadSign());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHelperThatRunsOrAnswersInTimeNeverHasTheSign(bool isIdleAtFirst)
    {
        StartHelper();
        if (isIdleAtFirst)
        {
            // Without a game the helper writes nothing, and it answers the first file of the mod.
            _isHelperRunning = false;
            _now += HEARTBEAT_LIFETIME * 2;
        }
        _mod.StartGame();
        Play(FIRST_ANSWER_WAIT);
        Assert.Empty(ReadSign());

        StartHelper();
        for (TimeSpan played = TimeSpan.Zero; played < SIGN_REPEAT + SIGN_TIME; played += LOOK_INTERVAL)
        {
            Play(LOOK_INTERVAL);
            Assert.Empty(ReadSign());
        }
    }

    [Fact]
    public void AHelperThatHasGoneQuietHasTheSignOnceTheWaitForItsAnswerIsOver()
    {
        StartHelper();
        _isHelperRunning = false;
        _now += HEARTBEAT_LIFETIME * 2;
        _mod.StartGame();
        Play(LOOK_INTERVAL);

        Play(FIRST_ANSWER_WAIT + SIGN_DELAY - LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.Equal(OFF_TITLE, ReadSign()[0]);
    }

    [Fact]
    public void TheSignGoesOnceTheHelperIsBackAndComesAnewAfterTheNextStop()
    {
        ShowSign();

        StartHelper();
        Play(LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        StopHelper();
        Play(SIGN_DELAY);
        Assert.Empty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.NotEmpty(ReadSign());
    }

    [Fact]
    public void UnderThePauseMenuTheSignIsNotDrawnAndInMultiplayerItNeverComes()
    {
        ShowSign();

        _mod.IsPauseMenuOpen = true;
        Assert.Empty(ReadSign());

        _mod.IsPauseMenuOpen = false;
        Assert.NotEmpty(ReadSign());

        _mod = LoadScripts();
        _mod.IsMultiplayerClient = true;
        _mod.StartGame();
        Play(SIGN_DELAY * 2);
        Assert.Empty(ReadSign());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(150, 0.5)]
    [InlineData(300, 1)]
    [InlineData(13_500, 1)]
    [InlineData(14_250, 0.5)]
    public void TheWholeSignFadesInAndOut(int shownMilliseconds, double expectedOpacity)
    {
        ShowSign();
        _now += TimeSpan.FromMilliseconds(shownMilliseconds);
        _mod.Draw();

        Assert.All(_mod.DrawnTexts, text => Assert.Equal(expectedOpacity, text.Color.Alpha, TOLERANCE));
        Assert.Equal(expectedOpacity, Assert.Single(_mod.DrawnPictures).Alpha, TOLERANCE);
        Assert.Equal(BACKGROUND_OPACITY * expectedOpacity, _mod.DrawnShapes[0].Color.Alpha, TOLERANCE);
        Assert.All(_mod.DrawnShapes.Skip(1), border => Assert.Equal(expectedOpacity, border.Color.Alpha, TOLERANCE));
    }

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsTheSignStandsAboveTheVersionLineAndHoldsAllItDraws(string textSize, int screenWidth, int screenHeight) =>
        AssertSignFits(InstalledGame.ReadScreen(textSize, screenWidth, screenHeight));

    [Fact]
    public void AGameThatDrawsAnotherWayGetsAPlainLineInPlaceOfTheSign()
    {
        ModScriptHost mod = _mod;
        mod.Evaluate("getRenderer = nil");
        ShowSign();
        // The line that takes the place of the sign is drawn from the next frame on.
        mod.Draw();

        Assert.Equal($"{OFF_TITLE}. {SAVE_LINE} {START_ENTRY_LINE}", mod.Draw());

        Play(SIGN_REPEAT - SIGN_TIME);
        Assert.Null(mod.Draw());

        Play(SIGN_TIME);
        Assert.Equal($"{OFF_TITLE}. {SAVE_LINE} {START_ENTRY_LINE}", mod.Draw());
        Assert.Contains("drawing the sign in the corner failed", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);

        _mod = LoadScripts();
    }

    [Fact]
    public void AGameThatDrawsAnotherWayGetsNoPlainLineForANewerHelper()
    {
        ReleaseHelper(NEWER_VERSION);
        ModScriptHost mod = _mod;
        mod.Evaluate("getRenderer = nil");
        ShowNewsSign();
        mod.Draw();

        Assert.Null(mod.Draw());
        Assert.Contains("drawing the sign in the corner failed", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);

        _mod = LoadScripts();
    }

    [Fact]
    public void AClockThatIsSetBackHoldsNoSignBack()
    {
        ShowSign();

        _now -= ONE_DAY;
        Play(LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(SIGN_REPEAT);
        Assert.NotEmpty(ReadSign());
    }

    [Theory]
    [InlineData(WATCHER_VERSION, OFF_CARD)]
    [InlineData(WATCHER_VERSION_WITHOUT_START_ENTRY, OFF_CARD_WITHOUT_START_ENTRY)]
    public void InTheMainMenuACardSaysThatTheHelperIsOffAndHowToStartIt(string watcherVersion, string expectedCard)
    {
        StopHelper(watcherVersion);
        EnterMainMenu();

        Assert.Equal(expectedCard, ReadCard());

        WaitInMenu(SIGN_REPEAT);

        Assert.Equal(expectedCard, ReadCard());
        Assert.False(_mod.Evaluate("return BetterSavesWindow.instance ~= nil").Boolean);
    }

    [Fact]
    public void HideHoldsUntilTheGameLoadsItsScriptsAnew()
    {
        StopHelper();
        EnterMainMenu();
        _mod.Evaluate($"cardThatWasThere = {CARD}");

        _mod.Evaluate($"{CARD}.hideButton:forceClick()");
        WaitInMenu(LOOK_INTERVAL);

        Assert.Null(ReadCard());
        // The game takes the hover text of a button away only once the button is hidden.
        Assert.False(_mod.Evaluate("return cardThatWasThere:isVisible()").Boolean);

        // Who hides the card also wants no word that the helper is back.
        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());

        StopHelper();
        WaitInMenu(SIGN_REPEAT);
        Assert.Null(ReadCard());

        _mod = LoadScripts();
        EnterMainMenu();
        Assert.Equal(OFF_CARD, ReadCard());
    }

    [Fact]
    public void OnceTheHelperIsBackTheCardSaysSoForFiveSeconds()
    {
        StopHelper();
        EnterMainMenu();

        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(ON_CARD, ReadCard());

        WaitInMenu(ON_CARD_TIME - LOOK_INTERVAL);
        Assert.Equal(ON_CARD, ReadCard());

        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());

        StopHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(OFF_CARD, ReadCard());
    }

    [Theory]
    [InlineData(80)]
    [InlineData(28_800)]
    public void AfterTheComputerSleptTheHelperHasTimeToAnswerBeforeItCountsAsOff(int sleptSeconds)
    {
        StartHelper();
        EnterMainMenu();
        WaitInMenu(FIRST_ANSWER_WAIT);
        _now += HEARTBEAT_INTERVAL;
        _mod.FrontEndTick();

        // The helper slept too, so its last file is older than any it writes while the computer is on.
        _isHelperRunning = false;
        _now += TimeSpan.FromSeconds(sleptSeconds);
        WaitInMenu(FIRST_ANSWER_WAIT);
        Assert.Null(ReadCard());

        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(OFF_CARD, ReadCard());
    }

    [Fact]
    public void WithoutAHelperTheMainMenuOpensTheSetupAndHasNoCard()
    {
        EnterMainMenu();

        Assert.Equal(MISSING_HEALTH, _mod.GetHealth());
        Assert.Null(ReadCard());
        Assert.True(_mod.Evaluate("return BetterSavesWindow.instance ~= nil").Boolean);

        // The first sign of life of a helper that has just been installed.
        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());
    }

    [Fact]
    public void ThePauseMenuHasNoCardSinceItsButtonSaysIt()
    {
        StopHelper();
        _mod.StartGame();
        _mod.IsPauseMenuOpen = true;
        Play(SIGN_DELAY * 2);

        Assert.Null(ReadCard());
    }

    [Fact]
    public void OnlyOneCardStandsOnTheButton()
    {
        WriteDueRating();
        // The scripts read the answers about the rating only once.
        _mod = LoadScripts();
        StartHelper();
        EnterMainMenu();
        Assert.Equal([RATING_CARD_TYPE], ReadCardTypes());

        StopHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal([CARD_TYPE], ReadCardTypes());

        StartHelper();
        WaitInMenu(ON_CARD_TIME);
        Assert.Equal([CARD_TYPE], ReadCardTypes());

        // One look takes the card away, and the next finds the place free.
        WaitInMenu(LOOK_INTERVAL * 2);
        Assert.Equal([RATING_CARD_TYPE], ReadCardTypes());
    }

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsEverythingFitsInTheCardAndTheCardOnTheScreen(string textSize, int screenWidth, int screenHeight) =>
        AssertCardsFit(InstalledGame.ReadScreen(textSize, screenWidth, screenHeight));

    [Fact]
    public void AMenuThatTheGameHasChangedIsTriedOnceAndCostsTheCardAndNothingElse()
    {
        ModScriptHost mod = _mod;
        mod.EnterMainMenu();
        mod.Evaluate(
            """
            tryCount = 0
            MainScreen.instance.addChild = function()
                tryCount = tryCount + 1
                error("A game update has changed the menu.")
            end
            """);
        StopHelper();
        WaitInMenu(LOOK_INTERVAL * 4);

        Assert.Null(ReadCard());
        Assert.Equal(1, mod.Evaluate("return tryCount").Number);
        Assert.Contains("showing the card about the helper failed", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);

        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(PROTECTED_HEALTH, mod.GetHealth());

        _mod = LoadScripts();
    }

    [Fact]
    public void ANewerHelperThatThePlayerFetchesHasASmallSignForTenSecondsOnceInTwelveHours()
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        _mod.StartGame();
        // The first look starts the wait.
        Play(LOOK_INTERVAL);

        Play(SIGN_DELAY - LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());
        Assert.Empty(_mod.DrawnPictures);
        DateTimeOffset shownAt = _now;

        Play(NEWS_SIGN_TIME - LOOK_INTERVAL);
        Assert.NotEmpty(ReadSign());

        Play(LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(SIGN_REPEAT);
        Assert.Empty(ReadSign());

        _now = shownAt + NEWS_SIGN_PAUSE - SIGN_DELAY * 3;
        LoadSave();
        AssertNoSignWhilePlaying(SIGN_DELAY * 2);

        LoadSave();
        Play(LOOK_INTERVAL + SIGN_DELAY);
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());
    }

    [Fact]
    public void ASaveThatStaysOpenForTwelveHoursHasTheSmallSignAgain()
    {
        ReleaseHelper(NEWER_VERSION);
        ShowNewsSign();
        Play(NEWS_SIGN_TIME);
        Assert.Empty(ReadSign());

        _now += NEWS_SIGN_PAUSE;
        Play(LOOK_INTERVAL);

        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());
    }

    [Fact]
    public void TheNextVersionDoesNotWaitForTheTwelveHoursOfTheOneBefore()
    {
        ReleaseHelper(NEWER_VERSION);
        ShowNewsSign();
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());

        ReleaseHelper(EVEN_NEWER_VERSION);
        ShowNewsSign();
        Assert.Equal([EVEN_NEWER_NEWS_TITLE, WINDOW_LINE], ReadSign());
    }

    [Fact]
    public void TheNewsAreBlueAndAWarningIsOrange()
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        Assert.Equal(NEWS_COLOR, ReadCardTitleColor());

        StopHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(WARNING_COLOR, ReadCardTitleColor());

        LoadSave();
        Play(LOOK_INTERVAL + SIGN_DELAY);
        Assert.Equal(WARNING_COLOR, ReadSignTitleColor());

        StartHelper();
        Play(LOOK_INTERVAL + SIGN_DELAY);
        Assert.Equal(NEWS_COLOR, ReadSignTitleColor());
    }

    [Theory]
    [InlineData(HelperUpdateState.Fetching)]
    [InlineData(HelperUpdateState.Waiting)]
    [InlineData(HelperUpdateState.Installing)]
    public void AHelperThatUpdatesItselfIsNoNews(HelperUpdateState updateState)
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelper();
        EnterMainMenu();
        WaitInMenu(UPDATE_START_TIME - LOOK_INTERVAL * 3);
        Assert.Null(ReadCard());

        _updateState = updateState;
        for (TimeSpan waited = TimeSpan.Zero; waited < UPDATE_START_TIME * 3; waited += LOOK_INTERVAL)
        {
            WaitInMenu(LOOK_INTERVAL);
            Assert.Null(ReadCard());
        }

        LoadSave();
        AssertNoSignWhilePlaying(UPDATE_START_TIME + SIGN_DELAY * 2);
    }

    [Theory]
    // A copy without its installer cannot update itself.
    [InlineData(HelperUpdateState.None)]
    [InlineData(HelperUpdateState.Unreachable)]
    [InlineData(HelperUpdateState.WrongFile)]
    [InlineData(HelperUpdateState.NotInstalled)]
    public void AHelperThatShouldUpdateItselfAndDoesNotIsNewsAfterTenSeconds(HelperUpdateState updateState)
    {
        ReleaseHelper(NEWER_VERSION);
        _updateState = updateState;
        StartHelper();
        EnterMainMenu();
        WaitInMenu(UPDATE_START_TIME - LOOK_INTERVAL * 2);
        Assert.Null(ReadCard());

        WaitInMenu(LOOK_INTERVAL * 2);
        Assert.Equal(NEWS_CARD, ReadCard());

        LoadSave();
        Play(UPDATE_START_TIME + SIGN_DELAY - LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(LOOK_INTERVAL * 2);
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());
    }

    [Fact]
    public void TheNewsGoOnceTheNewerHelperIsThere()
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        Assert.Equal(NEWS_CARD, ReadCard());

        _isHelperRunning = false;
        Announce(NEWER_VERSION, isStopped: false);
        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());

        LoadSave();
        AssertNoSignWhilePlaying(SIGN_DELAY * 2);
    }

    [Fact]
    public void HideKeepsTheNewsAwayUntilTheNextVersion()
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        Assert.Equal(NEWS_CARD, ReadCard());
        Assert.False(_mod.Evaluate("return BetterSavesWindow.instance ~= nil").Boolean);

        _mod.Evaluate($"{CARD}.hideButton:forceClick()");
        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());

        LoadSave();
        AssertNoSignWhilePlaying(SIGN_DELAY * 2);

        _mod = LoadScripts();
        EnterMainMenu();
        Assert.Null(ReadCard());

        ReleaseHelper(EVEN_NEWER_VERSION);
        EnterMainMenu();
        Assert.Equal(EVEN_NEWER_NEWS_CARD, ReadCard());
    }

    [Fact]
    public void HideKeepsNoWarningAway()
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        _mod.Evaluate($"{CARD}.hideButton:forceClick()");
        WaitInMenu(LOOK_INTERVAL);

        StopHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(OFF_CARD, ReadCard());
    }

    [Fact]
    public void HideOnAWarningKeepsNoNewsAway()
    {
        ReleaseHelper(NEWER_VERSION);
        StopHelper();
        EnterMainMenu();
        _mod.Evaluate($"{CARD}.hideButton:forceClick()");
        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());

        StartHelperThatIsUpdatedByHand();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(NEWS_CARD, ReadCard());
    }

    [Theory]
    [InlineData(false, NEWS_CARD)]
    [InlineData(true, OFF_CARD)]
    public void TheCardStaysTheSameSoThatAPressOnItsButtonCounts(bool isHelperOff, string expectedCard)
    {
        ReleaseHelper(NEWER_VERSION);
        if (isHelperOff)
        {
            StopHelper();
        }
        else
        {
            StartHelperThatIsUpdatedByHand();
        }
        EnterMainMenu();
        Assert.Equal(expectedCard, ReadCard());
        _mod.Evaluate($"TestUi.firstCard = {CARD}");

        WaitInMenu(LOOK_INTERVAL * 2);

        Assert.True(_mod.Evaluate($"return TestUi.firstCard == {CARD}").Boolean);
    }

    [Fact]
    public void TheCardWithTheNewsGoesWhileTheWindowIsOpen()
    {
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        Assert.Equal(NEWS_CARD, ReadCard());

        _mod.Evaluate($"{MENU_BUTTON}:forceClick()");
        WaitInMenu(LOOK_INTERVAL);
        Assert.Null(ReadCard());

        _mod.Evaluate("BetterSavesWindow.instance:close()");
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(NEWS_CARD, ReadCard());
    }

    [Fact]
    public void AnAnswerThatCannotBeReadIsNone()
    {
        ReleaseHelper(NEWER_VERSION);
        Directory.CreateDirectory(_workspace.Paths.ModChannelDirectoryPath);
        File.WriteAllText(Path.Combine(_workspace.Paths.ModChannelDirectoryPath, NEWS_FILE_NAME), "protocol=1\nhiddenVersion=\nsignVersion=1.1.0\nsignUnixMs=soon\nend=1\n");
        _mod = LoadScripts();
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        Assert.Equal(NEWS_CARD, ReadCard());

        LoadSave();
        Play(LOOK_INTERVAL + SIGN_DELAY);
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());
    }

    [Fact]
    public void AClockThatIsSetBackHoldsNoNewsBack()
    {
        ReleaseHelper(NEWER_VERSION);
        ShowNewsSign();

        _now -= ONE_DAY;
        Play(LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(SIGN_REPEAT);
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());
    }

    [Fact]
    public void ThatTheHelperIsOffGoesBeforeTheNews()
    {
        ReleaseHelper(NEWER_VERSION);
        ShowNewsSign();
        Assert.Equal([NEWS_TITLE, WINDOW_LINE], ReadSign());

        StopHelper();
        Play(LOOK_INTERVAL);
        Assert.Empty(ReadSign());

        Play(SIGN_DELAY);
        Assert.Equal([OFF_TITLE, SAVE_LINE, START_ENTRY_LINE], ReadSign());

        _mod = LoadScripts();
        EnterMainMenu();
        Assert.Equal(OFF_CARD, ReadCard());

        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(ON_CARD, ReadCard());

        // One look takes the card away, and the next finds the place free.
        WaitInMenu(ON_CARD_TIME + LOOK_INTERVAL);
        Assert.Equal(NEWS_CARD, ReadCard());
    }

    [Fact]
    public void TheCardWithTheNewsWaitsForTheOneThatAsksForALike()
    {
        WriteDueRating();
        ReleaseHelper(NEWER_VERSION);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        Assert.Equal([RATING_CARD_TYPE], ReadCardTypes());

        WaitInMenu(UPDATE_START_TIME * 2);
        Assert.Equal([RATING_CARD_TYPE], ReadCardTypes());

        _mod.Evaluate("BetterSavesRatingCard.instance.laterButton:forceClick()");
        WaitInMenu(LOOK_INTERVAL * 2);
        Assert.Equal([CARD_TYPE], ReadCardTypes());
    }

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsTheNewsFitAndStandAboveSpiffo(string textSize, int screenWidth, int screenHeight) =>
        AssertNewsFit(InstalledGame.ReadScreen(textSize, screenWidth, screenHeight));

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void InEveryLanguageTheSignsAndTheCardsFit(string language)
    {
        UserInterfaceScreen screen = InstalledGame.ReadScreen(InstalledGame.NARROWEST_COMMON_SCREEN, language);
        GameTranslation translation = GameTranslation.Read(language);

        AssertSignFits(screen, translation);
        AssertCardsFit(screen, translation);
        AssertNewsFit(screen, translation);
    }

    private void AssertSignFits(UserInterfaceScreen screen, GameTranslation? translation = null)
    {
        _mod = LoadScripts(screen, translation);

        foreach (bool hasPicture in new[] { true, false })
        {
            _mod.HasSpiffoPicture = hasPicture;
            ShowSign();
            _mod.Draw();
            Box sign = ToBox(_mod.DrawnShapes[0]);
            Assert.Equal(FindText("OFF_TITLE"), _mod.DrawnTexts[0].Text);
            List<Box> contents = [.. _mod.DrawnTexts.Select((text, index) => MeasureText(text, index == 0 ? MEDIUM_FONT : SMALL_FONT))];

            Assert.True(new Box(0, 0, screen.Width, screen.Height).Contains(sign), $"The sign {sign} is not all on the screen.");
            Assert.True(sign.IsOnWholeDots, $"The sign stands between dots, at {sign}.");
            Assert.Equal(screen.Width - VERSION_LINE_RIGHT_MARGIN, sign.Right);
            Assert.Equal(screen.Height - VERSION_LINE_BOTTOM_MARGIN - MeasureHeight(SMALL_FONT), sign.Bottom);
            Assert.All(_mod.DrawnShapes, shape => Assert.True(sign.Contains(ToBox(shape)), $"The border at {ToBox(shape)} is outside the sign {sign}."));
            Assert.Equal(hasPicture ? 1 : 0, _mod.DrawnPictures.Count);
            if (hasPicture)
            {
                DrawnPicture picture = _mod.DrawnPictures[0];
                Assert.Equal(ModScriptHost.RESTING_SPIFFO_PICTURE_PATH, picture.PicturePath);
                contents.Add(FindVisibleBox(RESTING_SPIFFO, new Box(picture.TopLeft.X, picture.TopLeft.Y, picture.Width, picture.Height)));
            }
            Assert.All(contents, content => Assert.True(sign.Contains(content), $"{content} is outside the sign {sign}."));
            Assert.All(contents, content => Assert.False(contents.Exists(other => !ReferenceEquals(other, content) && other.Overlaps(content)), $"{content} runs into something else in the sign."));

            StartHelper();
            Play(LOOK_INTERVAL);
        }
    }

    private void AssertCardsFit(UserInterfaceScreen screen, GameTranslation? translation = null)
    {
        _mod = LoadScripts(screen, translation);
        StopHelper();
        EnterMainMenu();
        AssertCardFits(JoinTexts("OFF_TITLE", "GAMES_WITHOUT_BACKUPS", "HOW_TO_START", "HIDE"), RESTING_SPIFFO, ModScriptHost.RESTING_SPIFFO_PICTURE_PATH);

        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        AssertCardFits(JoinTexts("ON_TITLE", "ON_LINE"), PACKING_SPIFFO, ModScriptHost.SPIFFO_PICTURE_PATH);
    }

    private void AssertNewsFit(UserInterfaceScreen screen, GameTranslation? translation = null)
    {
        ReleaseHelper(NEWER_VERSION, screen, translation);
        StartHelperThatIsUpdatedByHand();
        EnterMainMenu();
        string title = _mod.Evaluate($"return BetterSavesUpdate.describe('{NEWER_VERSION}')").String;
        AssertCardFits($"{title}\n{JoinTexts("PRESS_BUTTON_BELOW", "HIDE")}");

        _mod = LoadScripts(screen, translation);
        _mod.MoodleSizeOption = LARGEST_MOODLE_SIZE_OPTION;
        ShowNewsSign();
        _mod.Draw();
        Box sign = ToBox(_mod.DrawnShapes[0]);
        List<Box> contents = [.. _mod.DrawnTexts.Select((text, index) => MeasureText(text, index == 0 ? MEDIUM_FONT : SMALL_FONT))];
        double spiffoBottom = screen.Height - VERSION_LINE_BOTTOM_MARGIN - MeasureHeight(SMALL_FONT);

        Assert.True(new Box(0, 0, screen.Width, screen.Height).Contains(sign), $"The sign {sign} is not all on the screen.");
        Assert.True(sign.IsOnWholeDots, $"The sign stands between dots, at {sign}.");
        Assert.Equal(screen.Width - VERSION_LINE_RIGHT_MARGIN, sign.Right);
        Assert.True(sign.Bottom < spiffoBottom - LARGEST_MOODLE_SIZE, $"The sign ends at {sign.Bottom}, where Spiffo stands from {spiffoBottom - LARGEST_MOODLE_SIZE} on.");
        Assert.Equal(2, contents.Count);
        Assert.All(contents, content => Assert.True(sign.Contains(content), $"{content} is outside the sign {sign}."));
        Assert.Equal(contents[0].X - sign.X, sign.Right - contents.Max(static content => content.Right));
        Assert.False(contents[0].Overlaps(contents[1]));
    }

    private string FindText(string key) => _mod.Evaluate($"return BetterSavesText.TEXT.{key}").String;

    private string JoinTexts(params ReadOnlySpan<string> keys)
    {
        List<string> texts = new(keys.Length);
        foreach (string key in keys)
        {
            texts.Add(FindText(key));
        }
        return string.Join('\n', texts);
    }

    private ModScriptHost LoadScripts(UserInterfaceScreen? screen = null, GameTranslation? translation = null) =>
        new(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _now.ToUnixTimeMilliseconds(), hasUserInterface: true, screen: screen, translation: translation)
        {
            ModDirectoryPath = ReleasedModDirectoryPath
        };

    private string ReleasedModDirectoryPath => Path.Combine(_workspace.RootPath, MOD_DIRECTORY_NAME);

    /// <summary>
    /// Loads the scripts anew, since they read the file of the release only once.
    /// </summary>
    private void ReleaseHelper(string helperVersion, UserInterfaceScreen? screen = null, GameTranslation? translation = null)
    {
        string releaseFilePath = Path.Combine(ReleasedModDirectoryPath, RELEASE_FILE_PATH);
        Directory.CreateDirectory(Path.GetDirectoryName(releaseFilePath) ?? ReleasedModDirectoryPath);
        File.WriteAllText(releaseFilePath, MakeRelease.GetReleaseFileContent(helperVersion, RELEASE_FINGERPRINT, RELEASE_REPOSITORY));
        _mod = LoadScripts(screen, translation);
    }

    private void StartHelperThatIsUpdatedByHand()
    {
        _isHelperUpdatedByHand = true;
        StartHelper();
    }

    /// <summary>
    /// The game loads its scripts anew for every save.
    /// </summary>
    private void LoadSave()
    {
        _mod = LoadScripts();
        _mod.StartGame();
    }

    private void ShowNewsSign()
    {
        StartHelperThatIsUpdatedByHand();
        _mod.StartGame();
        Play(LOOK_INTERVAL + SIGN_DELAY);
    }

    private void AssertNoSignWhilePlaying(TimeSpan time)
    {
        for (TimeSpan played = TimeSpan.Zero; played < time; played += LOOK_INTERVAL)
        {
            Play(LOOK_INTERVAL);
            Assert.Empty(ReadSign());
        }
    }

    private void ShowSign()
    {
        StopHelper();
        _mod.StartGame();
        Play(LOOK_INTERVAL + SIGN_DELAY);
    }

    private void EnterMainMenu()
    {
        _mod.EnterMainMenu();
        WaitInMenu(LOOK_INTERVAL * 2);
    }

    private void Play(TimeSpan time) => Advance(time, _mod.Tick);

    private void WaitInMenu(TimeSpan time) => Advance(time, _mod.FrontEndTick);

    private void Advance(TimeSpan time, Action tick)
    {
        for (TimeSpan advanced = TimeSpan.Zero; advanced < time; advanced += LOOK_INTERVAL)
        {
            _now += LOOK_INTERVAL;
            if (_isHelperRunning)
            {
                Announce(WATCHER_VERSION, isStopped: false);
            }
            tick();
        }
    }

    private void StartHelper()
    {
        _isHelperRunning = true;
        Announce(WATCHER_VERSION, isStopped: false);
    }

    private void StopHelper(string watcherVersion = WATCHER_VERSION)
    {
        _isHelperRunning = false;
        Announce(watcherVersion, isStopped: true);
    }

    private void Announce(string watcherVersion, bool isStopped) =>
        Assert.True(_channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = watcherVersion,
            HeartbeatUnixMilliseconds = _now.ToUnixTimeMilliseconds(),
            IsStopped = isStopped,
            Settings = new BetterSavesOptions { UpdateAutomatically = !_isHelperUpdatedByHand },
            BackupListRevision = 1,
            UpdateState = _updateState
        }));

    private void WriteDueRating()
    {
        Directory.CreateDirectory(_workspace.Paths.ModChannelDirectoryPath);
        File.WriteAllText(Path.Combine(_workspace.Paths.ModChannelDirectoryPath, RATING_FILE_NAME), DUE_RATING);
        BackupListing listing = new()
        {
            Backup = new BackupDescriptor
            {
                FilePath = Path.Combine(@"C:\Backups", BackupNaming.BuildFileName(_now.DateTime, BackupKind.Scheduled, SaveCompleteness.FullSave)),
                Identity = _workspace.Identity,
                CreatedLocal = _now.DateTime,
                Kind = BackupKind.Scheduled,
                Completeness = SaveCompleteness.FullSave,
                SizeBytes = 1_000
            },
            CreatedUtc = _now
        };
        Assert.True(_channel.TryWriteBackupList(1, [listing], TimeZoneInfo.Utc));
    }

    private List<string> ReadSign()
    {
        _mod.Draw();
        return [.. _mod.DrawnTexts.Select(static text => text.Text)];
    }

    private string ReadSignTitleColor()
    {
        _mod.Draw();
        DrawnColor color = _mod.DrawnTexts[0].Color;
        return FormattableString.Invariant($"{color.Red} {color.Green} {color.Blue}");
    }

    private string ReadCardTitleColor() =>
        _mod.Evaluate($"local color = {CARD}.content.titleColor return table.concat({{ color.r, color.g, color.b }}, ' ')").String;

    /// <summary>
    /// Returns the lines of the card and the title of its button, or null when there is no card.
    /// </summary>
    private string? ReadCard()
    {
        _mod.Evaluate("TestUi.drawFrame()");
        List<string> lines = [.. ReadDrawnTexts(_mod).Where(static text => text.OwnerType == CARD_TYPE).Select(static text => text.Text)];
        if (lines.Count == 0)
        {
            return null;
        }

        string buttonTitle = _mod.Evaluate($"return {CARD}.hideButton and {CARD}.hideButton.title or ''").String;
        if (buttonTitle.Length > 0)
        {
            lines.Add(buttonTitle);
        }
        return string.Join('\n', lines);
    }

    private List<string> ReadCardTypes()
    {
        _mod.Evaluate("TestUi.drawFrame()");
        return [.. ReadDrawnTexts(_mod).Select(static text => text.OwnerType).Where(static ownerType => ownerType is CARD_TYPE or RATING_CARD_TYPE).Distinct()];
    }

    private void AssertCardFits(string expectedCard, string? spiffo = null, string expectedPicturePath = "")
    {
        Assert.Equal(expectedCard, ReadCard());
        Assert.Equal(expectedPicturePath, _mod.Evaluate("return table.concat(TestUi.drawnPictures, ',')").String);

        Box card = ReadBox(_mod, CARD);
        Box menuButton = ReadBox(_mod, MENU_BUTTON);
        List<Box> contents = [.. ReadDrawnTexts(_mod).Where(static text => text.OwnerType == CARD_TYPE).Select(static text => text.Box)];
        double roomAboveTheTitle = contents[0].Y - card.Y;
        double roomBelowTheLastLine = card.Bottom - contents[^1].Bottom;
        if (spiffo is not null)
        {
            contents.Add(FindVisibleBox(spiffo, Assert.Single(ReadDrawnBoxes(_mod, PICTURE_DRAWING))));
        }
        if (_mod.Evaluate($"return {CARD}.hideButton ~= nil").Boolean)
        {
            contents.Add(ReadBox(_mod, $"{CARD}.hideButton"));
        }

        Assert.Equal(menuButton.Right, card.Right);
        Assert.Equal(menuButton.Y - BORDER_SPACING, card.Bottom);
        Assert.Equal(roomAboveTheTitle, roomBelowTheLastLine);
        if (spiffo is null)
        {
            Assert.Equal(contents[0].X - card.X, card.Right - contents.Max(static content => content.Right));
        }
        Assert.True(new Box(0, 0, _mod.ScreenWidth, _mod.ScreenHeight).Contains(card), $"The card {card} is not all on the screen.");
        Assert.True(card.IsOnWholeDots, $"The card stands between dots, at {card}.");
        Assert.All(contents, content => Assert.True(card.Contains(content), $"{content} is outside the card {card}."));
        Assert.All(contents, content => Assert.False(contents.Exists(other => !ReferenceEquals(other, content) && other.Overlaps(content)), $"{content} runs into something else in the card."));
    }

    private Box MeasureText(DrawnText text, string font)
    {
        double width = _mod.Evaluate($"return getTextManager():MeasureStringX('{font}', [[{text.Text}]])").Number;
        return new Box(text.Place.X, text.Place.Y, width, MeasureHeight(font));
    }

    private double MeasureHeight(string font) => _mod.Evaluate($"return getTextManager():getFontHeight('{font}')").Number;

    /// <summary>
    /// The file of a picture has a transparent edge around the part that shows.
    /// </summary>
    private Box FindVisibleBox(string spiffo, Box picture)
    {
        double ReadPart(string name) => _mod.Evaluate($"return BetterSavesReminder.{spiffo}.{name}").Number;

        double scale = picture.Width / ReadPart("WIDTH");
        return new Box(
            picture.X + ReadPart("VISIBLE_LEFT") * scale,
            picture.Y + ReadPart("VISIBLE_TOP") * scale,
            (ReadPart("VISIBLE_RIGHT") - ReadPart("VISIBLE_LEFT")) * scale,
            (ReadPart("VISIBLE_BOTTOM") - ReadPart("VISIBLE_TOP")) * scale);
    }

    private static Box ToBox(DrawnShape shape) => new(shape.First.X, shape.First.Y, shape.Third.X - shape.First.X, shape.Third.Y - shape.First.Y);
}
