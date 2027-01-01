using System.Globalization;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;
using static BetterSaves.Tests.GameIntegration.ElementReader;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModRatingTests : IDisposable
{
    private const string LUA_DIRECTORY_NAME = "Lua";
    private const string OTHER_SAVE_NAME = "AnotherSave";
    private const string OTHER_FORENAME = "Carla";
    private const string CHARACTER_NAME = $"{ModScriptHost.CHARACTER_FORENAME} {ModScriptHost.CHARACTER_SURNAME}";
    private const string FACTS_AT_DEATH = " (12 h, 214 kills, dead)";
    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";
    private const string TOO_OLD_WATCHER_VERSION = "0.0.9";
    private const string PROTECTED_HEALTH = "protected";
    // The id is the one in UserInterfaceStandIn.lua.
    private const string WORKSHOP_PAGE = "https://steamcommunity.com/sharedfiles/filedetails/?id=1234567890";

    private const string CARD = "BetterSavesRatingCard.instance";
    private const string CARD_TYPE = "BetterSavesRatingCard";
    private const string MENU_BUTTON = "MainScreen.instance.betterSavesButton";
    private const string RATE_BUTTON = "rateButton";
    private const string LATER_BUTTON = "laterButton";
    private const string NEVER_BUTTON = "neverButton";

    private const string QUESTION_END = "\nA like on Steam helps other players find it.\nLike on Steam | Later | No, thanks";
    private const string LAST_QUESTION_END = "\nA like on Steam helps other players find it.\nLike on Steam | No, thanks";
    private const string RESCUE_CARD = $"Better Saves brought {CHARACTER_NAME} back.{QUESTION_END}";

    private const string LOCAL_TIME_FORMAT = "yyyy-MM-dd HH:mm";
    private const string LONG_FORENAME = "Maximilian Alexander Featherstonehaugh-Worthington of Muldraugh, the Third of That Name,";
    private const int BORDER_SPACING = 10;

    private static readonly TimeSpan LOCAL_TIME_OFFSET = TimeSpan.FromHours(2);
    private static readonly TimeSpan FRAME = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MINUTES_THAT_COUNT = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ONE_MINUTE = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ONE_DAY = TimeSpan.FromDays(1);
    private static readonly TimeSpan PAUSE_AFTER_LATER = TimeSpan.FromDays(14);
    private static readonly TimeSpan THANKS_TIME = TimeSpan.FromSeconds(5);

    // A little longer than BetterSavesClient.lua takes a heartbeat for a sign of life.
    private static readonly TimeSpan HEARTBEAT_LIFETIME = TimeSpan.FromSeconds(91);

    // The file the mod itself wrote once the card was due, since playing that far takes most of the time of a test.
    private static readonly Lazy<(string Rating, DateTimeOffset Time)> DUE_CARD = new(static () =>
    {
        using ModRatingTests player = new();
        player.CompleteFirstGoBack();
        player.GoBack();
        player.Play(MINUTES_THAT_COUNT);
        return (File.ReadAllText(player.RatingFilePath), player._now);
    });

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly SaveIdentity _otherIdentity = new(TestWorkspace.GAME_MODE, OTHER_SAVE_NAME);
    private readonly List<BackupListing> _backups = [];
    private UserInterfaceScreen? _screen;
    private GameTranslation? _translation;
    private ModScriptHost _mod;
    private string _forename = ModScriptHost.CHARACTER_FORENAME;
    private string _factsAtDeath = FACTS_AT_DEATH;
    private string _surname = ModScriptHost.CHARACTER_SURNAME;
    private DateTimeOffset _now = new(2026, 12, 1, 12, 0, 0, LOCAL_TIME_OFFSET);
    private long _noticeId;
    private ModNoticeKind _noticeKind;
    private long _commandId;
    private ModCommandState _commandState;

    public ModRatingTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _mod = LoadScripts();
        AddBackup(_workspace.Identity, BackupKind.Scheduled);
        AddBackup(_otherIdentity, BackupKind.Scheduled);
    }

    public enum Obstacle
    {
        ThePlayerPlays,
        TheCharacterIsDead,
        AScreenOfTheGameIsOpen,
        AGoBackRuns,
        TheLastBackupFailed,
        TheHelperIsMissing,
        TheHelperHasStopped,
        TheHelperIsTooOld,
        AControllerIsUsed
    }

    public static TheoryData<string> Languages => new(GameTranslation.Languages);

    private string RatingFilePath => Path.Combine(_workspace.Paths.ModChannelDirectoryPath, "rating.txt");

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

    [Fact]
    public void TheCardComesAfterGoBacksOnTwoDaysAndNotAfterTwoOnOneDay()
    {
        LoadSave();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        GoBack();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        GoBack(identity: _otherIdentity);
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        _now += ONE_DAY;
        GoBack(identity: _otherIdentity);
        Play(MINUTES_THAT_COUNT);
        Assert.Null(ReadCard());

        OpenPauseMenu();
        Assert.Equal("Better Saves keeps 5 backups of your saves." + QUESTION_END, ReadCard());
    }

    [Theory]
    [InlineData(ModScriptHost.CHARACTER_FORENAME, RESCUE_CARD)]
    [InlineData(OTHER_FORENAME, null)]
    public void TheFirstRescueIsEnoughOnceTheCharacterThatDiedHasPlayedForTenMinutes(string playedForename, string? expectedCard)
    {
        GoBack(isAfterDeath: true);
        _mod.CharacterForename = playedForename;
        Play(MINUTES_THAT_COUNT - ONE_MINUTE);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        ClosePauseMenu();
        Play(ONE_MINUTE);
        OpenPauseMenu();
        Assert.Equal(expectedCard, ReadCard());
    }

    [Theory]
    // Both are the first of December in UTC, two hours behind this player.
    [InlineData("2026-12-01 23:55", "2026-12-02 00:30", true)]
    // In UTC the first is still the first of December.
    [InlineData("2026-12-02 01:00", "2026-12-02 12:00", false)]
    public void TheDayOfAGoBackIsTheOneOnThePlayersClockWhenItIsMade(string firstLocalTime, string secondLocalTime, bool isTwoDays)
    {
        _now = ToTime(firstLocalTime);
        GoBack();
        Play(MINUTES_THAT_COUNT);
        _now = ToTime(secondLocalTime);
        GoBack();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();

        Assert.Equal(isTwoDays, ReadCard() is not null);
    }

    [Fact]
    public void AGoBackThatEndsOnceTheGameIsClosedCountsForTheDayItWasAskedFor()
    {
        GoBack();
        Play(MINUTES_THAT_COUNT);
        StartGameAgain();
        AskToGoBack(_workspace.Identity);

        _now += ONE_DAY;
        _commandState = ModCommandState.Done;
        StartGameAgain();
        LoadSave();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        StartGameAgain();
        AskToGoBack(_workspace.Identity);
        _now += ONE_DAY;
        _commandState = ModCommandState.Done;
        StartGameAgain();
        LoadSave();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.NotNull(ReadCard());
    }

    [Fact]
    public void AGoBackThatFailedDoesNotCount()
    {
        CompleteFirstGoBack();
        StartGameAgain();
        AskToGoBack(_workspace.Identity);
        AnswerCommand(ModCommandState.Failed);
        LoadSave();
        Play(MINUTES_THAT_COUNT);
        TellAboutBackup(ModNoticeKind.Backup);
        OpenPauseMenu();

        Assert.Null(ReadCard());
    }

    [Fact]
    public void AGoBackCountsAfterTenMinutesThatAreReallyPlayedInItsSave()
    {
        CompleteFirstGoBack();
        GoBack();
        Play(MINUTES_THAT_COUNT - ONE_MINUTE);
        GoBack();
        Play(MINUTES_THAT_COUNT - ONE_MINUTE);

        OpenPauseMenu();
        Play(ONE_MINUTE * 2);
        _now += TimeSpan.FromHours(1);
        ClosePauseMenu();
        LoadSave(_otherIdentity);
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        LoadSave();
        Play(ONE_MINUTE);
        OpenPauseMenu();
        Assert.NotNull(ReadCard());
    }

    [Fact]
    public void ADeathInTheTenMinutesEndsAGoBackAndOneInAnotherSaveDoesNot()
    {
        CompleteFirstGoBack();
        GoBack();
        Play(ONE_MINUTE);
        Die();
        _mod.IsPlayerDead = false;
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        GoBack();
        LoadSave(_otherIdentity);
        Die();
        LoadSave();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.NotNull(ReadCard());
    }

    [Theory]
    [InlineData(ModScriptHost.CHARACTER_FORENAME, ModScriptHost.CHARACTER_SURNAME, FACTS_AT_DEATH, CHARACTER_NAME)]
    [InlineData(" " + ModScriptHost.CHARACTER_FORENAME, "", FACTS_AT_DEATH, ModScriptHost.CHARACTER_FORENAME)]
    // As the mod wrote it before version 1.0.3.
    [InlineData(ModScriptHost.CHARACTER_FORENAME, ModScriptHost.CHARACTER_SURNAME, "", CHARACTER_NAME)]
    public void AfterADeathTheCardNamesTheCharacterThatIsPlayedAgain(string forename, string surname, string facts, string expectedName)
    {
        _forename = forename;
        _surname = surname;
        _factsAtDeath = facts;
        CompleteFirstGoBack();
        GoBack(isAfterDeath: true);
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();

        Assert.Equal($"Better Saves brought {expectedName} back.{QUESTION_END}", ReadCard());
    }

    [Fact]
    public void TheNewestGoBackThatCountsDecidesWhatTheCardSays()
    {
        CompleteFirstGoBack(isAfterDeath: true);
        GoBack();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.StartsWith("Better Saves keeps 4 backups of your saves.", ReadCard(), StringComparison.Ordinal);

        GoBack(isAfterDeath: true);
        OpenPauseMenu();
        Assert.StartsWith("Better Saves keeps 5 backups of your saves.", ReadCard(), StringComparison.Ordinal);
        ClosePauseMenu();

        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Equal(RESCUE_CARD, ReadCard());
    }

    [Fact]
    public void ACharacterThatDidNotDieIsNotNamed()
    {
        CompleteFirstGoBack();
        GoBack(isAfterDeath: true);
        _mod.CharacterForename = OTHER_FORENAME;
        Play(MINUTES_THAT_COUNT);
        _backups.RemoveRange(1, _backups.Count - 1);
        Announce();
        OpenPauseMenu();

        Assert.Equal("Better Saves keeps 1 backup of your saves." + QUESTION_END, ReadCard());

        ClosePauseMenu();
        _backups.Clear();
        Announce();
        OpenPauseMenu();
        Assert.Null(ReadCard());
    }

    [Fact]
    public void ADeathBeforeAnEarlierGoBackNamesNobody()
    {
        CompleteFirstGoBack(isAfterDeath: true);
        GoBack(hasSafetyBackup: false);
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();

        Assert.StartsWith("Better Saves keeps 3 backups of your saves.", ReadCard(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Thank you!\nThe mod's page is open in Steam.\n")]
    [InlineData(false, "Thank you!\nThe mod's page is open in your browser.\n")]
    public void RateOnSteamOpensThePageThanksForFiveSecondsAndNeverAsksAgain(bool isSteamOverlayEnabled, string expectedThanks)
    {
        MakeCardDue();
        _mod.Evaluate($"TestUi.isSteamOverlayEnabled = {(isSteamOverlayEnabled ? "true" : "false")}");
        OpenPauseMenu();
        Box question = ReadBox(_mod, CARD);

        ClickCard(RATE_BUTTON);
        _now += THANKS_TIME - FRAME * 2;
        AdvanceAndTick();

        Assert.Equal(expectedThanks, ReadCard());
        Assert.True(ReadBox(_mod, CARD).Height < question.Height);
        Assert.Equal(WORKSHOP_PAGE, _mod.Evaluate($"return table.concat(TestUi.{(isSteamOverlayEnabled ? "overlayPages" : "openedPages")}, ' ')").String);

        AdvanceAndTick();

        Assert.Null(ReadCard());
        AssertNeverAsksAgain();
    }

    [Fact]
    public void NoThanksNeverAsksAgain()
    {
        MakeCardDue();
        OpenPauseMenu();
        _mod.Evaluate($"cardThatWasThere = {CARD}");

        ClickCard(NEVER_BUTTON);
        AdvanceAndTick();

        Assert.Null(ReadCard());
        // The game takes the hover text of a button away only once the button is hidden.
        Assert.False(_mod.Evaluate("return cardThatWasThere:isVisible()").Boolean);
        AssertNeverAsksAgain();
    }

    [Fact]
    public void AnAnswerAlsoHoldsForTheGoBackThatIsPlayedWhenItIsGiven()
    {
        MakeCardDue();
        GoBack();
        Play(ONE_MINUTE);
        OpenPauseMenu();

        ClickCard(NEVER_BUTTON);
        ClosePauseMenu();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();

        Assert.Null(ReadCard());
    }

    [Fact]
    public void LaterBringsTheCardBackAfterAGoBackThatIsMadeTwoWeeksLater()
    {
        MakeCardDue();
        OpenPauseMenu();

        ClickCard(LATER_BUTTON);
        AdvanceAndTick();
        DateTimeOffset laterTime = _now;
        Assert.Null(ReadCard());

        _now = laterTime + PAUSE_AFTER_LATER - ONE_MINUTE;
        GoBack(isAfterDeath: true);
        Play(MINUTES_THAT_COUNT);
        StartGameAgain();
        Assert.Null(ReadCard());

        GoBack();
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.EndsWith(QUESTION_END, ReadCard(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheThirdCardHasNoLaterAndIsTheLast()
    {
        MakeCardDue();

        foreach (string expectedEnd in new[] { QUESTION_END, QUESTION_END, LAST_QUESTION_END })
        {
            OpenPauseMenu();
            Assert.EndsWith(expectedEnd, ReadCard(), StringComparison.Ordinal);

            ClickCard(expectedEnd == LAST_QUESTION_END ? NEVER_BUTTON : LATER_BUTTON);
            AdvanceAndTick();
            _now += PAUSE_AFTER_LATER;
            GoBack();
            Play(MINUTES_THAT_COUNT);
        }

        OpenPauseMenu();
        Assert.Null(ReadCard());
    }

    [Fact]
    public void ACardWithoutAnAnswerStaysInBothMenusAlsoAfterANewStartOfTheGame()
    {
        MakeCardDue();
        OpenPauseMenu();
        Assert.NotNull(ReadCard());

        ClosePauseMenu();
        Assert.Null(ReadCard());

        _now += PAUSE_AFTER_LATER;
        StartGameAgain();
        Assert.NotNull(ReadCard());

        LoadSave();
        Assert.Null(ReadCard());

        OpenPauseMenu();
        Assert.NotNull(ReadCard());
    }

    [Theory]
    // The first as a crash leaves it, without its last line, and the second changed by hand.
    [InlineData("protocol=1\nisDue=1\n", false)]
    [InlineData("protocol=1\nisDue=1\nlaterCount=many\nanswerUnixMs=\nend=1\n", true)]
    public void ADamagedFileBreaksNothing(string rating, bool isCardExpected)
    {
        Announce();
        File.WriteAllText(RatingFilePath, rating);
        StartGameAgain();

        Assert.Equal(isCardExpected, ReadCard() is not null);
    }

    [Theory]
    [InlineData(Obstacle.ThePlayerPlays)]
    [InlineData(Obstacle.TheCharacterIsDead)]
    [InlineData(Obstacle.AScreenOfTheGameIsOpen)]
    [InlineData(Obstacle.AGoBackRuns)]
    [InlineData(Obstacle.TheLastBackupFailed)]
    [InlineData(Obstacle.TheHelperIsMissing)]
    [InlineData(Obstacle.TheHelperHasStopped)]
    [InlineData(Obstacle.TheHelperIsTooOld)]
    [InlineData(Obstacle.AControllerIsUsed)]
    public void TheCardStaysAwayAndComesBackByItself(Obstacle obstacle)
    {
        MakeCardDue();
        OpenPauseMenu();
        Assert.NotNull(ReadCard());

        PutInTheWay(obstacle);
        AdvanceAndTick();
        Assert.Null(ReadCard());

        TakeOutOfTheWay(obstacle);
        AdvanceAndTick();
        Assert.NotNull(ReadCard());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCardStaysOnTheScreenWhileABackupRuns(bool isAskedForByThePlayer)
    {
        MakeCardDue();
        OpenPauseMenu();
        Assert.NotNull(ReadCard());

        if (isAskedForByThePlayer)
        {
            Assert.True(_mod.BackUpNow().WasAsked);
        }

        Announce(isBusy: true);
        AdvanceAndTick();
        Assert.NotNull(ReadCard());

        TellAboutBackup(ModNoticeKind.Backup);
        AdvanceAndTick();
        Assert.NotNull(ReadCard());
    }

    [Fact]
    public void TheCardStaysAwayWhileAGoBackFromInsideASaveRunsInTheMainMenu()
    {
        MakeCardDue();
        OpenPauseMenu();
        AskToGoBack(_workspace.Identity);
        StartGameAgain();
        Assert.Null(ReadCard());

        AnswerCommand(ModCommandState.Done);
        AdvanceAndTickInMenu();
        Assert.NotNull(ReadCard());
    }

    [Fact]
    public void AFailureCountsUntilSomethingNewerWorksAlsoAfterANewStartOfTheGame()
    {
        MakeCardDue();
        TellAboutBackup(ModNoticeKind.Backup);
        StartGameAgain();
        Assert.NotNull(ReadCard());

        AskToGoBack(_workspace.Identity);
        AnswerCommand(ModCommandState.Failed);
        Assert.Null(ReadCard());

        // The helper still tells of the backup that worked before the failure.
        StartGameAgain();
        Assert.Null(ReadCard());

        TellAboutBackup(ModNoticeKind.Backup);
        AdvanceAndTickInMenu();
        Assert.NotNull(ReadCard());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACommandThatNeitherBacksUpNorGoesBackHidesNothingAndItsFailureCountsForNothing(bool isDeletion)
    {
        MakeCardDue();
        StartGameAgain();
        string saveKey = _workspace.Identity.ToString();

        Assert.True((isDeletion ? _mod.DeleteBackups(saveKey) : _mod.OpenBackupFolder(saveKey, string.Empty)).WasAsked);
        _commandId = _channel.TryReadCommand()?.CommandId ?? 0;
        AdvanceAndTickInMenu();
        Assert.NotNull(ReadCard());

        AnswerCommand(ModCommandState.Failed);
        Assert.NotNull(ReadCard());
    }

    [Fact]
    public void InMultiplayerAndInACopyThatIsNotFromTheWorkshopNoCardComes()
    {
        MakeCardDue();
        _mod = LoadScripts();
        _mod.IsMultiplayerClient = true;
        _mod.StartGame();
        OpenPauseMenu();
        Assert.Null(ReadCard());

        _mod = LoadScripts();
        _mod.Evaluate("TestUi.workshopId = ''");
        _mod.EnterMainMenu();
        Announce();
        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();
        Assert.Null(ReadCard());
    }

    [Fact]
    public void TheCardStandsAboveTheModsButtonAndAboveTheNewsPanelThatIsOpenThere()
    {
        MakeCardDue();
        OpenPauseMenu();
        Box menuButton = ReadBox(_mod, MENU_BUTTON);
        Box card = ReadBox(_mod, CARD);

        Assert.Equal(menuButton.Right, card.Right);
        Assert.Equal(menuButton.Y - BORDER_SPACING, card.Bottom);

        // The panel of Mod Update and Alert System as it opens, with a picture that is higher than the panel.
        _mod.Evaluate(
            """
            local panel = ISPanel:new(1500, 700.5, 400, 260)
            panel.collapsed = false
            panel.spiffoTexture = { getHeight = function() return 300 end }
            MainScreen.instance.alertSystem = panel
            """);
        AdvanceAndTick();
        Assert.Equal(700 - 40 - BORDER_SPACING, ReadBox(_mod, CARD).Bottom);

        _mod.Evaluate("MainScreen.instance.alertSystem.y = 50");
        AdvanceAndTick();
        Assert.Equal(BORDER_SPACING, ReadBox(_mod, CARD).Y);

        _mod.Evaluate("MainScreen.instance.alertSystem.collapsed = true");
        AdvanceAndTick();
        Assert.Equal(card, ReadBox(_mod, CARD));

        _mod.Evaluate("MainScreen.instance.alertSystem.collapsed = false MainScreen.instance.alertSystem:setVisible(false)");
        AdvanceAndTick();
        Assert.Equal(card, ReadBox(_mod, CARD));
    }

    [Fact]
    public void RateStandsApartFromTheOtherButtonsAndEachSaysWhatItDoes()
    {
        MakeCardDue();
        OpenPauseMenu();
        _mod.Evaluate("TestUi.drawFrame()");
        Box card = ReadBox(_mod, CARD);
        Box rate = ReadBox(_mod, $"{CARD}.{RATE_BUTTON}");
        Box later = ReadBox(_mod, $"{CARD}.{LATER_BUTTON}");
        Box never = ReadBox(_mod, $"{CARD}.{NEVER_BUTTON}");
        ElementText title = ReadDrawnTexts(_mod).First(static text => text.OwnerType == CARD_TYPE);
        double padding = title.Box.Y - card.Y;

        Assert.Equal(title.Box.X, rate.X);
        Assert.Equal(card.Right - padding, never.Right);
        Assert.Equal(never.X - BORDER_SPACING, later.Right);
        Assert.Equal(card.Bottom - padding, never.Bottom);
        Assert.True(_mod.Evaluate($"return {CARD}.{RATE_BUTTON}.hasAcceptColor").Boolean);

        Assert.Equal("Opens the mod's page on Steam.", ReadTooltip(RATE_BUTTON));
        Assert.Equal("Asks again after a go-back, in two weeks or later.", ReadTooltip(LATER_BUTTON));
        Assert.Equal("Never asks again.", ReadTooltip(NEVER_BUTTON));
    }

    [Fact]
    public void ShortTextsLeaveEnoughRoomForTheButtons()
    {
        StartGameAgain();
        _mod.Evaluate(
            """
            shortCard = BetterSavesRatingCard:new({ title = "Hi", detail = "Hi", isQuestion = true })
            shortCard:initialise()
            MainScreen.instance:addChild(shortCard)
            """);

        Assert.True(ReadBox(_mod, $"shortCard.{RATE_BUTTON}").Right + BORDER_SPACING <= ReadBox(_mod, $"shortCard.{LATER_BUTTON}").X);
    }

    [Fact]
    public void ThePictureIsLoadedSmoothedAndKeepsTheShapeOfItsFile()
    {
        MakeCardDue();
        OpenPauseMenu();

        double width = _mod.Evaluate($"return {CARD}.pictureWidth").Number;
        double height = _mod.Evaluate($"return {CARD}.pictureHeight").Number;
        double fileShape = _mod.Evaluate($"return {CARD}.picture:getWidth() / {CARD}.picture:getHeight()").Number;

        Assert.Equal(height * fileShape, width, tolerance: 0.5);
        Assert.True(_mod.Evaluate($"return {CARD}.picture.isSmoothed").Boolean);
        Assert.False(_mod.Evaluate("return TestUi.isTextureFilteringOn").Boolean);
    }

    [InstalledGameTheory]
    [InlineData("1x", 1920, 1080)]
    [InlineData("2x", 2560, 1440)]
    [InlineData("3x", 1366, 768)]
    [InlineData("4x", 3840, 2160)]
    [InlineData("4x", 1280, 720)]
    public void WithTheGamesOwnFontsEverythingFitsInTheCardAndTheCardOnTheScreen(string textSize, int screenWidth, int screenHeight)
    {
        GameFonts fonts = InstalledGame.ReadFonts(textSize) ?? throw new InvalidOperationException("The game was not found.");
        _screen = new UserInterfaceScreen(screenWidth, screenHeight, fonts);
        MakeCardDue();
        AssertCardFits("Better Saves keeps ");

        _forename = LONG_FORENAME;
        GoBack(isAfterDeath: true);
        Play(MINUTES_THAT_COUNT);
        AssertCardFits("Better Saves brought Maximilian");
        AssertCardIsBesideTheMenu();

        ClickCard(RATE_BUTTON);
        AssertCardFits("Thank you!");
    }

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void InEveryLanguageEverythingFitsInTheCardAndTheCardOnTheScreen(string language)
    {
        _screen = InstalledGame.ReadScreen(InstalledGame.NARROWEST_COMMON_SCREEN, language);
        _translation = GameTranslation.Read(language);
        MakeCardDue();
        AssertCardFits(FindText("ASK_FOR_LIKE"));

        // The mod keeps the name of a character that a go-back has saved in its file.
        File.WriteAllText(RatingFilePath, DUE_CARD.Value.Rating.Replace("characterName=", $"characterName={LONG_FORENAME}", StringComparison.Ordinal));
        LoadSave();
        AssertCardFits("Maximilian");
        AssertCardIsBesideTheMenu();

        ClickCard(RATE_BUTTON);
        AssertCardFits(FindText("THANKS"));
    }

    [Fact]
    public void ANewMenuOfTheGameGetsACardOfItsOwn()
    {
        MakeCardDue();
        StartGameAgain();
        Assert.NotNull(ReadCard());

        _mod.Evaluate(
            """
            local newMainScreen = {}
            for key, value in pairs(MainScreen.instance) do
                newMainScreen[key] = value
            end
            newMainScreen.children = {}
            newMainScreen.betterSavesButton = nil
            oldMainScreen = MainScreen.instance
            MainScreen.instance = newMainScreen
            """);
        _mod.EnterMainMenu();
        AdvanceAndTickInMenu();

        Assert.True(_mod.Evaluate($"return {CARD}.parent == MainScreen.instance").Boolean);
        Assert.DoesNotContain(CARD_TYPE, _mod.Evaluate(
            """
            local types = {}
            for index, child in ipairs(oldMainScreen.children) do
                types[index] = child.Type
            end
            return table.concat(types, " ")
            """).String, StringComparison.Ordinal);

        _mod.Evaluate("MainScreen.instance.betterSavesButton = nil");
        AdvanceAndTickInMenu();
        Assert.Null(ReadCard());
    }

    [Fact]
    public void AMenuThatTheGameHasChangedIsTriedOnceAndCostsTheCardAndNothingElse()
    {
        MakeCardDue();
        _mod = LoadScripts();
        _mod.EnterMainMenu();
        _mod.Evaluate(
            """
            tryCount = 0
            MainScreen.instance.addChild = function()
                tryCount = tryCount + 1
                error("A game update has changed the menu.")
            end
            """);
        Announce();
        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();

        Assert.Null(ReadCard());
        Assert.Equal(1, _mod.Evaluate("return tryCount").Number);
        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Contains("showing the card that asks for a rating failed", Assert.Single(_mod.ReportedProblems), StringComparison.Ordinal);
        _mod = LoadScripts();
    }

    [Fact]
    public void APageThatCannotBeOpenedClosesTheCardForGood()
    {
        MakeCardDue();
        OpenPauseMenu();
        _mod.Evaluate("openUrl = nil");

        ClickCard(RATE_BUTTON);
        AdvanceAndTick();

        Assert.Null(ReadCard());
        Assert.Single(_mod.ReportedProblems);
        AssertNeverAsksAgain();
    }

    private static DateTimeOffset ToTime(string localTime) =>
        new(DateTime.ParseExact(localTime, LOCAL_TIME_FORMAT, CultureInfo.InvariantCulture), LOCAL_TIME_OFFSET);

    private ModScriptHost LoadScripts() =>
        new(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _now.ToUnixTimeMilliseconds(), hasUserInterface: true, screen: _screen, translation: _translation)
        {
            LocalTimeOffset = LOCAL_TIME_OFFSET,
            CharacterForename = _forename,
            CharacterSurname = _surname
        };

    private void StartGameAgain()
    {
        _mod = LoadScripts();
        _mod.EnterMainMenu();
        Announce();
        AdvanceAndTickInMenu();
    }

    /// <summary>
    /// The game loads all scripts anew for every save it loads.
    /// </summary>
    private void LoadSave(SaveIdentity? identity = null)
    {
        _mod = LoadScripts();
        _mod.SaveName = (identity ?? _workspace.Identity).SaveName;
        _mod.StartGame();
        Announce();
        AdvanceAndTick();
    }

    private void Play(TimeSpan time)
    {
        DateTimeOffset end = _now + time;
        while (_now < end)
        {
            AdvanceAndTick();
        }
        Announce();
    }

    private void Die()
    {
        _mod.IsPlayerDead = true;
        _mod.RaisePlayerDeath();
    }

    private void OpenPauseMenu()
    {
        _mod.IsPauseMenuOpen = true;
        AdvanceAndTick();
        AdvanceAndTick();
    }

    private void ClosePauseMenu()
    {
        _mod.IsPauseMenuOpen = false;
        AdvanceAndTick();
    }

    private void MakeCardDue()
    {
        (string rating, DateTimeOffset time) = DUE_CARD.Value;
        _now = time;
        Announce();
        File.WriteAllText(RatingFilePath, rating);
        LoadSave();
    }

    private void CompleteFirstGoBack(bool isAfterDeath = false)
    {
        GoBack(isAfterDeath);
        Play(MINUTES_THAT_COUNT);
        _now += ONE_DAY;
    }

    /// <summary>
    /// Goes back at the main menu and loads the save, as the helper and the game do it.
    /// </summary>
    private void GoBack(bool isAfterDeath = false, SaveIdentity? identity = null, bool hasSafetyBackup = true)
    {
        StartGameAgain();
        SaveIdentity identityOfSave = identity ?? _workspace.Identity;
        AskToGoBack(identityOfSave);
        AnswerCommand(ModCommandState.Done);
        if (hasSafetyBackup)
        {
            AddBackup(identityOfSave, BackupKind.PreRestore, isAfterDeath ? PlayerState.Dead : PlayerState.Alive, $"{_forename} {_surname}{_factsAtDeath}".Trim());
        }
        LoadSave(identityOfSave);
    }

    private void AskToGoBack(SaveIdentity identity)
    {
        Assert.True(_mod.Restore(identity.ToString(), "2026-12-01_11-00-00_scheduled_full.zip").WasAsked);
        _commandId = _channel.TryReadCommand()?.CommandId ?? 0;
    }

    private void AnswerCommand(ModCommandState commandState)
    {
        _commandState = commandState;
        Announce();
        AdvanceAndTickInMenu();
    }

    private void TellAboutBackup(ModNoticeKind noticeKind)
    {
        // As in WatcherService.cs, a notice is numbered by its time.
        _noticeId = _now.ToUnixTimeMilliseconds();
        _noticeKind = noticeKind;
        Announce();
    }

    private void AssertNeverAsksAgain()
    {
        _now += PAUSE_AFTER_LATER;
        GoBack(isAfterDeath: true);
        Play(MINUTES_THAT_COUNT);
        OpenPauseMenu();
        Assert.Null(ReadCard());

        StartGameAgain();
        Assert.Null(ReadCard());
    }

    private void PutInTheWay(Obstacle obstacle)
    {
        Action putInTheWay = obstacle switch
        {
            Obstacle.ThePlayerPlays => () => _mod.IsPauseMenuOpen = false,
            Obstacle.TheCharacterIsDead => Die,
            Obstacle.AScreenOfTheGameIsOpen => () => _mod.Evaluate("MainScreen.instance.bottomPanel:setVisible(false)"),
            Obstacle.AGoBackRuns => () => AskToGoBack(_otherIdentity),
            Obstacle.TheLastBackupFailed => () => TellAboutBackup(ModNoticeKind.Warning),
            Obstacle.TheHelperIsMissing => () => File.Delete(_channel.AnnouncementFilePath),
            Obstacle.TheHelperHasStopped => () => _now += HEARTBEAT_LIFETIME,
            Obstacle.TheHelperIsTooOld => () => Announce(watcherVersion: TOO_OLD_WATCHER_VERSION),
            Obstacle.AControllerIsUsed => () => _mod.Evaluate("TestUi.mainMenuJoypad = { id = 0 }"),
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), $"Not expected: {obstacle}")
        };
        putInTheWay();
    }

    private void TakeOutOfTheWay(Obstacle obstacle)
    {
        Action takeOutOfTheWay = obstacle switch
        {
            Obstacle.ThePlayerPlays => () => _mod.IsPauseMenuOpen = true,
            Obstacle.TheCharacterIsDead => () => _mod.IsPlayerDead = false,
            Obstacle.AScreenOfTheGameIsOpen => () => _mod.Evaluate("MainScreen.instance.bottomPanel:setVisible(true)"),
            Obstacle.AGoBackRuns => () => AnswerCommand(ModCommandState.Done),
            Obstacle.TheLastBackupFailed => () => TellAboutBackup(ModNoticeKind.Backup),
            Obstacle.TheHelperIsMissing or Obstacle.TheHelperHasStopped or Obstacle.TheHelperIsTooOld => () => Announce(),
            Obstacle.AControllerIsUsed => () => _mod.Evaluate("TestUi.mainMenuJoypad = nil"),
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), $"Not expected: {obstacle}")
        };
        takeOutOfTheWay();
    }

    /// <summary>
    /// Returns the lines the card draws and then the titles of its buttons from left to right, or null when there is no card.
    /// </summary>
    private string? ReadCard()
    {
        _mod.Evaluate("TestUi.drawFrame()");
        List<string> lines = [.. ReadDrawnTexts(_mod).Where(static text => text.OwnerType == CARD_TYPE).Select(static text => text.Text)];

        if (lines.Count == 0)
        {
            return null;
        }

        lines.Add(_mod.Evaluate(
            $$"""
            local buttons = {}
            for index, button in ipairs({{CARD}}.children) do
                buttons[index] = button
            end
            table.sort(buttons, function(first, second) return first.x < second.x end)
            local titles = {}
            for index, button in ipairs(buttons) do
                titles[index] = button.title
            end
            return table.concat(titles, " | ")
            """).String);
        return string.Join('\n', lines);
    }

    private void ClickCard(string buttonName) => _mod.Evaluate($"{CARD}.{buttonName}:forceClick()");

    private string ReadTooltip(string buttonName) => _mod.Evaluate($"return {CARD}.{buttonName}.tooltip").String;

    private string FindText(string key) => _mod.Evaluate($"return BetterSavesText.TEXT.{key}").String;

    private void AssertCardIsBesideTheMenu()
    {
        double cardLeft = ReadBox(_mod, CARD).X;

        Assert.True(cardLeft > _mod.ScreenWidth * 0.2, $"The card begins at {cardLeft}, over the game's menu.");
    }

    private void AssertCardFits(string expectedText)
    {
        OpenPauseMenu();
        Assert.Contains(expectedText, ReadCard(), StringComparison.Ordinal);

        Box card = ReadBox(_mod, CARD);
        Box screen = new(0, 0, _mod.ScreenWidth, _mod.ScreenHeight);
        List<Box> contents = [.. ReadDrawnTexts(_mod).Where(static text => text.OwnerType == CARD_TYPE).Select(static text => text.Box)];
        contents.AddRange(ReadDrawnBoxes(_mod, PICTURE_DRAWING));
        double buttonCount = _mod.Evaluate($"return #{CARD}.children").Number;
        for (int buttonNumber = 1; buttonNumber <= buttonCount; buttonNumber++)
        {
            contents.Add(ReadBox(_mod, $"{CARD}.children[{buttonNumber}]"));
        }

        Assert.True(screen.Contains(card), $"The card {card} is not all on the screen.");
        Assert.True(card.IsOnWholeDots, $"The card stands between dots, at {card}.");
        Assert.All(contents, content => Assert.True(card.Contains(content), $"{content} is outside the card {card}."));
        Assert.All(contents, content => Assert.False(contents.Exists(other => !ReferenceEquals(other, content) && other.Overlaps(content)), $"{content} runs into something else in the card."));
    }

    private void AddBackup(SaveIdentity identity, BackupKind kind, PlayerState? playerState = null, string? characterName = null)
    {
        _backups.Insert(0, new BackupListing
        {
            Backup = new BackupDescriptor
            {
                FilePath = Path.Combine(@"C:\Backups", identity.GameMode, identity.SaveName, BackupNaming.BuildFileName(_now.DateTime, kind, SaveCompleteness.FullSave)),
                Identity = identity,
                CreatedLocal = _now.DateTime,
                Kind = kind,
                Completeness = SaveCompleteness.FullSave,
                SizeBytes = 1_000
            },
            CreatedUtc = _now,
            Game = new GameSnapshotInfo { PlayerState = playerState, CharacterName = characterName }
        });
    }

    private void Announce(bool isBusy = false, string watcherVersion = REQUIRED_WATCHER_VERSION)
    {
        Assert.True(_channel.TryWriteBackupList(_now.ToUnixTimeMilliseconds(), _backups, TimeZoneInfo.Utc));
        Assert.True(_channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = watcherVersion,
            HeartbeatUnixMilliseconds = _now.ToUnixTimeMilliseconds(),
            Settings = new BetterSavesOptions(),
            BackupListRevision = _now.ToUnixTimeMilliseconds(),
            NoticeId = _noticeId,
            NoticeKind = _noticeKind,
            CommandId = _commandId,
            CommandState = _commandState,
            IsBusy = isBusy
        }));
    }

    private void AdvanceAndTick()
    {
        _now += FRAME;
        _mod.Tick();
    }

    private void AdvanceAndTickInMenu()
    {
        _now += FRAME;
        _mod.FrontEndTick();
    }
}
