using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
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

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private ModScriptHost _mod;
    private DateTimeOffset _now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private bool _isHelperRunning;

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
    public void WithTheGamesOwnFontsTheSignStandsAboveTheVersionLineAndHoldsAllItDraws(string textSize, int screenWidth, int screenHeight)
    {
        GameFonts fonts = InstalledGame.ReadFonts(textSize) ?? throw new InvalidOperationException("The game was not found.");
        _mod = LoadScripts(new UserInterfaceScreen(screenWidth, screenHeight, fonts));

        foreach (bool hasPicture in new[] { true, false })
        {
            _mod.HasSpiffoPicture = hasPicture;
            ShowSign();
            _mod.Draw();
            Box sign = ToBox(_mod.DrawnShapes[0]);
            List<Box> contents = [.. _mod.DrawnTexts.Select((text, index) => MeasureText(text, index == 0 ? MEDIUM_FONT : SMALL_FONT))];

            Assert.True(new Box(0, 0, screenWidth, screenHeight).Contains(sign), $"The sign {sign} is not all on the screen.");
            Assert.True(sign.IsOnWholeDots, $"The sign stands between dots, at {sign}.");
            Assert.Equal(screenWidth - VERSION_LINE_RIGHT_MARGIN, sign.Right);
            Assert.Equal(screenHeight - VERSION_LINE_BOTTOM_MARGIN - fonts.Small.LineHeight, sign.Bottom);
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
        Assert.Contains("drawing the sign that the helper is off failed", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);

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
    public void WithTheGamesOwnFontsEverythingFitsInTheCardAndTheCardOnTheScreen(string textSize, int screenWidth, int screenHeight)
    {
        GameFonts fonts = InstalledGame.ReadFonts(textSize) ?? throw new InvalidOperationException("The game was not found.");
        _mod = LoadScripts(new UserInterfaceScreen(screenWidth, screenHeight, fonts));
        StopHelper();
        EnterMainMenu();
        AssertCardFits(OFF_CARD, RESTING_SPIFFO, ModScriptHost.RESTING_SPIFFO_PICTURE_PATH);

        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        AssertCardFits(ON_CARD, PACKING_SPIFFO, ModScriptHost.SPIFFO_PICTURE_PATH);
    }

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
        Assert.Contains("showing the card that the helper is off failed", Assert.Single(mod.ReportedProblems), StringComparison.Ordinal);

        StartHelper();
        WaitInMenu(LOOK_INTERVAL);
        Assert.Equal(PROTECTED_HEALTH, mod.GetHealth());

        _mod = LoadScripts();
    }

    private ModScriptHost LoadScripts(UserInterfaceScreen? screen = null) =>
        new(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _now.ToUnixTimeMilliseconds(), hasUserInterface: true, screen: screen);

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
            Settings = new BetterSavesOptions(),
            BackupListRevision = 1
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

    private void AssertCardFits(string expectedCard, string spiffo, string expectedPicturePath)
    {
        Assert.Equal(expectedCard, ReadCard());
        Assert.Equal(expectedPicturePath, _mod.Evaluate("return table.concat(TestUi.drawnPictures, ',')").String);

        Box card = ReadBox(_mod, CARD);
        Box menuButton = ReadBox(_mod, MENU_BUTTON);
        List<Box> contents = [.. ReadDrawnTexts(_mod).Where(static text => text.OwnerType == CARD_TYPE).Select(static text => text.Box)];
        double roomAboveTheTitle = contents[0].Y - card.Y;
        double roomBelowTheLastLine = card.Bottom - contents[^1].Bottom;
        contents.Add(FindVisibleBox(spiffo, Assert.Single(ReadDrawnBoxes(_mod, PICTURE_DRAWING))));
        if (_mod.Evaluate($"return {CARD}.hideButton ~= nil").Boolean)
        {
            contents.Add(ReadBox(_mod, $"{CARD}.hideButton"));
        }

        Assert.Equal(menuButton.Right, card.Right);
        Assert.Equal(menuButton.Y - BORDER_SPACING, card.Bottom);
        Assert.Equal(roomAboveTheTitle, roomBelowTheLastLine);
        Assert.True(new Box(0, 0, _mod.ScreenWidth, _mod.ScreenHeight).Contains(card), $"The card {card} is not all on the screen.");
        Assert.True(card.IsOnWholeDots, $"The card stands between dots, at {card}.");
        Assert.All(contents, content => Assert.True(card.Contains(content), $"{content} is outside the card {card}."));
        Assert.All(contents, content => Assert.False(contents.Exists(other => !ReferenceEquals(other, content) && other.Overlaps(content)), $"{content} runs into something else in the card."));
    }

    private Box MeasureText(DrawnText text, string font)
    {
        double width = _mod.Evaluate($"return getTextManager():MeasureStringX('{font}', '{text.Text}')").Number;
        double height = _mod.Evaluate($"return getTextManager():getFontHeight('{font}')").Number;
        return new Box(text.Place.X, text.Place.Y, width, height);
    }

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
