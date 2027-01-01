using System.Text;
using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModOptionsPageTests : IDisposable
{
    private const long START_UNIX_MILLISECONDS = 1_795_000_000_000;
    private const string LUA_DIRECTORY_NAME = "Lua";

    // Each is a little longer than the wait it has to outlast in the mod script.
    private const int POLL_STEP_MILLISECONDS = 600;
    private const int REPORT_STEP_MILLISECONDS = 5_100;
    private const int SETTINGS_ANSWER_TIMEOUT_MILLISECONDS = 20_100;
    private const int TIME_BETWEEN_TWO_RUNS_OF_THE_GAME_MILLISECONDS = 60_000;

    private const int INTERVAL_SLIDER_MINIMUM = 30;
    private const int INTERVAL_SLIDER_MAXIMUM = 300;
    private const int BACKUP_COUNT_SLIDER_MINIMUM = 20;
    private const int BACKUP_COUNT_SLIDER_MAXIMUM = 200;
    private const int DAILY_COUNT_SLIDER_MAXIMUM = 30;
    // On the steps of the interval slider, and not its default.
    private const int CHOSEN_INTERVAL_SECONDS = 50;

    private readonly TestWorkspace _workspace = new();
    private readonly string _luaDirectoryPath;
    private readonly ModChannel _channel;
    private ModScriptHost _mod;
    private long _nowUnixMilliseconds = START_UNIX_MILLISECONDS;

    public ModOptionsPageTests()
    {
        _luaDirectoryPath = Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME);
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _workspace.WriteSaveFile(BackupVerifier.SAVE_PICTURE_ENTRY_NAME, [1]);
        _mod = CreateMod();
    }

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void TheSlidersReachThirtyToThreeHundredSecondsAndTwentyToTwoHundredBackups()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        (double? intervalMinimum, double? intervalMaximum) = _mod.ReadSliderRange(ModProtocol.BACKUP_INTERVAL_KEY);
        (double? countMinimum, double? countMaximum) = _mod.ReadSliderRange(ModProtocol.MAX_BACKUP_COUNT_KEY);

        Assert.Equal(INTERVAL_SLIDER_MINIMUM, intervalMinimum);
        Assert.Equal(INTERVAL_SLIDER_MAXIMUM, intervalMaximum);
        Assert.Equal(BACKUP_COUNT_SLIDER_MINIMUM, countMinimum);
        Assert.Equal(BACKUP_COUNT_SLIDER_MAXIMUM, countMaximum);
    }

    [Fact]
    public void TheListInTheGameHasRoomForEveryBackupThatTheSlidersCanKeep()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        double keptBackupCount = _mod.ReadSliderRange(ModProtocol.MAX_BACKUP_COUNT_KEY).Maximum.GetValueOrDefault()
            + _mod.ReadSliderRange(ModProtocol.DAILY_BACKUP_COUNT_KEY).Maximum.GetValueOrDefault()
            + new BetterSavesOptions().PreRestoreBackupCount;

        Assert.InRange(keptBackupCount, BACKUP_COUNT_SLIDER_MAXIMUM, BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE);
    }

    [Fact]
    public void ThePageHasOnlyItsSettingsAndATooltipOfOneLineWhereALabelCannotSayAll()
    {
        // The longest tooltip that still fits on one line of the game's tooltip.
        const int LONGEST_TOOLTIP_LENGTH = 80;
        StartSaveWithOptionsScreen(new BetterSavesOptions());

        string page = _mod.Evaluate(
            """
            local lines = {}
            for _, item in ipairs(PZAPI.ModOptions.Dict.BetterSaves.data) do
                lines[#lines + 1] = item.type .. " " .. item.id .. "|" .. (item.tooltip or "")
            end
            return table.concat(lines, "\n")
            """).String;
        string[][] items = [.. page.Split('\n').Select(static item => item.Split('|'))];

        // First the backups, then what the player sees, then the helper.
        Assert.Equal(
            [
                $"slider {ModProtocol.BACKUP_INTERVAL_KEY}",
                $"slider {ModProtocol.MAX_BACKUP_COUNT_KEY}",
                $"slider {ModProtocol.DAILY_BACKUP_COUNT_KEY}",
                $"tickbox {ModProtocol.DELETE_BACKUPS_OF_DELETED_GAMES_KEY}",
                $"tickbox {ModProtocol.SHOW_NOTICES_KEY}",
                $"tickbox {ModProtocol.START_WITH_WINDOWS_KEY}",
                $"tickbox {ModProtocol.UPDATE_AUTOMATICALLY_KEY}"
            ],
            items.Select(static item => item[0]));
        Assert.All(items, static item => Assert.InRange(item[1].Length, 0, LONGEST_TOOLTIP_LENGTH));
    }

    [Fact]
    public void TheTooltipNamesTheDaysAfterWhichTheHelperDeletesTheBackupsOfADeletedGame()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());

        string tooltip = _mod.Evaluate($"return PZAPI.ModOptions.Dict.BetterSaves.dict.{ModProtocol.DELETE_BACKUPS_OF_DELETED_GAMES_KEY}.tooltip").String;

        Assert.StartsWith($"{new WatcherTimings().DeletedGameBackupLifetime.TotalDays} days after ", tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingOnThePageAndNoWordAboutItIsOnlyInEnglish()
    {
        _mod = CreateMod(translation: GameTranslation.CreateMarked());
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        string page = _mod.Evaluate(
            """
            local texts = {}
            for _, item in ipairs(PZAPI.ModOptions.Dict.BetterSaves.data) do
                texts[#texts + 1] = item.name
                texts[#texts + 1] = item.tooltip
            end
            return table.concat(texts, "\n")
            """).String;

        Assert.All(page.Split('\n'), static text => AssertIsMarked(text));

        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.PressApply();
        AssertIsMarked(_mod.Draw());

        AdvanceAndTick(SETTINGS_ANSWER_TIMEOUT_MILLISECONDS);
        AssertIsMarked(_mod.Draw());

        BetterSavesOptions takenSettings = ReadChange().ApplyTo(new BetterSavesOptions());
        Assert.Equal(CHOSEN_INTERVAL_SECONDS, takenSettings.BackupIntervalSeconds);
        Announce(takenSettings);
        AdvanceAndTick();
        AssertIsMarked(_mod.Draw());

        Announce(takenSettings, noticeId: 7, noticeText: "Better Saves: BACKUP FAILED. See the watcher log.", noticeKind: ModNoticeKind.Warning);
        AdvanceAndTick();
        AssertIsMarked(_mod.Draw());
    }

    [Fact]
    public void AValueBelowASliderWidensItAndIsKeptUntilThePlayerMovesIt()
    {
        // Written into config.json by hand, fewer than the slider offers.
        const int FEW_BACKUPS_COUNT = 5;
        StartSaveWithOptionsScreen(new BetterSavesOptions { MaxBackupCount = FEW_BACKUPS_COUNT });

        Assert.Equal(new SliderReading(FEW_BACKUPS_COUNT, FEW_BACKUPS_COUNT, "5", BACKUP_COUNT_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY));
        Assert.Equal(FEW_BACKUPS_COUNT, _mod.ReadSliderRange(ModProtocol.MAX_BACKUP_COUNT_KEY).Minimum);

        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.PressApply();
        string settingsFileText = File.ReadAllText(_channel.SettingsFilePath);

        Assert.Contains($"{ModProtocol.BACKUP_INTERVAL_KEY}={CHOSEN_INTERVAL_SECONDS}", settingsFileText, StringComparison.Ordinal);
        Assert.DoesNotContain(ModProtocol.MAX_BACKUP_COUNT_KEY, settingsFileText, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageShowsTheSettingsTheWatcherAnnounces()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions
        {
            BackupIntervalSeconds = 70,
            MaxBackupCount = 33,
            DailyBackupCount = 5,
            ShowInGameNotices = false,
            DeleteBackupsOfDeletedGames = false
        });

        Assert.Equal(new SliderReading(70, 70, "70", INTERVAL_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));
        Assert.Equal(new SliderReading(33, 33, "33", BACKUP_COUNT_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY));
        Assert.Equal(new SliderReading(5, 5, "5", DAILY_COUNT_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.DAILY_BACKUP_COUNT_KEY));
        Assert.Equal(new TickBoxReading(false, false), _mod.ReadTickBox(ModProtocol.SHOW_NOTICES_KEY));
        Assert.Equal(new TickBoxReading(false, false), _mod.ReadTickBox(ModProtocol.DELETE_BACKUPS_OF_DELETED_GAMES_KEY));

        _mod.PressApply();

        Assert.False(File.Exists(_channel.SettingsFilePath));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ThePageShowsHowWindowsStartsTheHelperAndWhetherItUpdatesItself(bool startsWithWindows, bool updatesAutomatically)
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions { UpdateAutomatically = updatesAutomatically }, startsWithWindows);

        Assert.Equal(new TickBoxReading(startsWithWindows, startsWithWindows), _mod.ReadTickBox(ModProtocol.START_WITH_WINDOWS_KEY));
        Assert.Equal(new TickBoxReading(updatesAutomatically, updatesAutomatically), _mod.ReadTickBox(ModProtocol.UPDATE_AUTOMATICALLY_KEY));

        _mod.SetTickBox(ModProtocol.START_WITH_WINDOWS_KEY, !startsWithWindows);
        _mod.SetTickBox(ModProtocol.UPDATE_AUTOMATICALLY_KEY, !updatesAutomatically);
        _mod.PressApply();
        ModSettingsChange change = ReadChange();

        Assert.Equal(!startsWithWindows, change.StartsWithWindows);
        Assert.Equal(!updatesAutomatically, change.ApplyTo(new BetterSavesOptions { UpdateAutomatically = updatesAutomatically }).UpdateAutomatically);
    }

    [Fact]
    public void AHelperThatDoesNotSayHowItStartsShowsBothSwitchesOn()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        string announcement = File.ReadAllText(_channel.AnnouncementFilePath);
        File.WriteAllText(_channel.AnnouncementFilePath, announcement.Replace($"{ModProtocol.UPDATE_AUTOMATICALLY_KEY}=1\n", string.Empty, StringComparison.Ordinal));
        AdvanceAndTick();

        Assert.DoesNotContain(ModProtocol.UPDATE_AUTOMATICALLY_KEY, File.ReadAllText(_channel.AnnouncementFilePath), StringComparison.Ordinal);
        Assert.Equal(new TickBoxReading(true, true), _mod.ReadTickBox(ModProtocol.START_WITH_WINDOWS_KEY));
        Assert.Equal(new TickBoxReading(true, true), _mod.ReadTickBox(ModProtocol.UPDATE_AUTOMATICALLY_KEY));

        _mod.PressApply();

        Assert.False(File.Exists(_channel.SettingsFilePath));
    }

    [Fact]
    public void AChangeOnThePageSendsOnlyWhatThePlayerChanged()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.SetTickBox(ModProtocol.SHOW_NOTICES_KEY, false);

        _mod.PressApply();

        ModSettingsChange change = ReadChange();
        BetterSavesOptions changedOptions = change.ApplyTo(new BetterSavesOptions { MaxBackupCount = 77, DeleteBackupsOfDeletedGames = false });
        string settingsFileText = File.ReadAllText(_channel.SettingsFilePath);

        Assert.Equal(_nowUnixMilliseconds, change.Revision);
        Assert.Equal(CHOSEN_INTERVAL_SECONDS, changedOptions.BackupIntervalSeconds);
        Assert.False(changedOptions.ShowInGameNotices);
        Assert.Equal(77, changedOptions.MaxBackupCount);
        Assert.False(changedOptions.DeleteBackupsOfDeletedGames);
        Assert.Equal(change.Revision, changedOptions.ModSettingsRevision);
        Assert.DoesNotContain(ModProtocol.MAX_BACKUP_COUNT_KEY, settingsFileText, StringComparison.Ordinal);
        Assert.DoesNotContain(ModProtocol.DELETE_BACKUPS_OF_DELETED_GAMES_KEY, settingsFileText, StringComparison.Ordinal);
        Assert.DoesNotContain(ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY, settingsFileText, StringComparison.Ordinal);
        Assert.Contains("sending the new settings", _mod.Draw(), StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyWithoutAChangeToTheModsOptionsSendsNothing()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());

        _mod.PressApply();

        Assert.False(File.Exists(_channel.SettingsFilePath));
        Assert.Null(_mod.Draw());
    }

    [Fact]
    public void WhatTheWatcherStillAnnouncesDoesNotUndoAChangeThatIsOnItsWay()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.PressApply();

        Announce(new BetterSavesOptions());
        AdvanceAndTick();

        Assert.Equal(
            new SliderReading(CHOSEN_INTERVAL_SECONDS, CHOSEN_INTERVAL_SECONDS, "50", INTERVAL_SLIDER_MAXIMUM),
            _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));
        Assert.True(ReadChange().HasSettings);
    }

    [Fact]
    public void OnceTheWatcherHasTakenAChangeThePlayerIsToldAndNothingIsLeftToTake()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions());
        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.PressApply();
        ModSettingsChange change = ReadChange();

        Announce(change.ApplyTo(new BetterSavesOptions()));
        AdvanceAndTick();

        Assert.Equal("Better Saves: settings saved. Backup every 50 s, keeping 50.", _mod.Draw());
        Assert.Equal(change.Revision, ReadChange().Revision);
        Assert.False(ReadChange().HasSettings);
        Assert.Equal(CHOSEN_INTERVAL_SECONDS, _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY).OptionValue);

        // The player is told once, not on every look at the watcher's file.
        AdvanceAndTick(REPORT_STEP_MILLISECONDS * 2);

        Assert.Null(_mod.Draw());
    }

    [Fact]
    public void ARoutineLineDoesNotHideTheAnswerToAChangeButAWarningDoes()
    {
        const string BACKUP_LINE = "Better Saves: backup 05:45 (live save)";
        const string WARNING_LINE = "Better Saves: BACKUP FAILED. See the watcher log.";

        StartSaveWithOptionsScreen(new BetterSavesOptions());
        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.PressApply();
        BetterSavesOptions takenSettings = ReadChange().ApplyTo(new BetterSavesOptions());

        // The watcher finishes a backup and takes the change at once, so one file tells the mod both.
        Announce(takenSettings, noticeId: 5, noticeText: BACKUP_LINE);
        AdvanceAndTick();

        Assert.Contains("settings saved", _mod.Draw(), StringComparison.Ordinal);

        // The next backup line comes while the answer is still on the screen.
        Announce(takenSettings, noticeId: 6, noticeText: BACKUP_LINE);
        AdvanceAndTick();

        Assert.Contains("settings saved", _mod.Draw(), StringComparison.Ordinal);

        Announce(takenSettings, noticeId: 7, noticeText: WARNING_LINE, noticeKind: ModNoticeKind.Warning);
        AdvanceAndTick();

        Assert.Equal(WARNING_LINE, _mod.Draw());
    }

    [Fact]
    public void WhenTheWatcherAnswersWithAnotherValueThePageFollows()
    {
        StartSaveWithOptionsScreen(new BetterSavesOptions { MaxBackupCount = 20 });
        _mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 30);
        _mod.PressApply();
        ModSettingsChange change = ReadChange();

        // The watcher took the change, and somebody edited config.json in the same moment.
        Announce(change.ApplyTo(new BetterSavesOptions()) with { MaxBackupCount = 25 });
        AdvanceAndTick();

        Assert.Equal(new SliderReading(25, 25, "25", BACKUP_COUNT_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY));
    }

    [Theory]
    [InlineData(true, 3600, 3600)]
    [InlineData(false, 3600, 3600)]
    [InlineData(true, 45, INTERVAL_SLIDER_MAXIMUM)]
    [InlineData(false, 45, INTERVAL_SLIDER_MAXIMUM)]
    [InlineData(false, 47, INTERVAL_SLIDER_MAXIMUM)]
    public void AValueTheSliderCannotReachIsShownAsItIsAndNeverSentBack(bool isScreenBuiltBeforeTheWatcherIsRead, int intervalSeconds, int sliderMaximum)
    {
        Announce(new BetterSavesOptions { BackupIntervalSeconds = intervalSeconds });

        if (isScreenBuiltBeforeTheWatcherIsRead)
        {
            _mod.BuildOptionsScreen();
            _mod.StartGame();
            AdvanceAndTick();
        }
        else
        {
            _mod.StartGame();
            AdvanceAndTick();
            _mod.BuildOptionsScreen();
        }

        string intervalText = intervalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(new SliderReading(intervalSeconds, intervalSeconds, intervalText, sliderMaximum), _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));

        _mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        _mod.PressApply();
        string settingsFileText = File.ReadAllText(_channel.SettingsFilePath);

        Assert.Contains($"{ModProtocol.MAX_BACKUP_COUNT_KEY}=40", settingsFileText, StringComparison.Ordinal);
        Assert.DoesNotContain(ModProtocol.BACKUP_INTERVAL_KEY, settingsFileText, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionValuesTheGameSavedEarlierGiveWayToWhatTheWatcherAnnounces()
    {
        // The game's own file of saved option values, from before config.json was edited.
        File.WriteAllText(
            Path.Combine(_luaDirectoryPath, ModScriptHost.SAVED_OPTIONS_FILE_NAME),
            $"slider|{ModScriptHost.MOD_OPTIONS_SECTION_ID}|{ModProtocol.BACKUP_INTERVAL_KEY}|90\r\ntickbox|{ModScriptHost.MOD_OPTIONS_SECTION_ID}|{ModProtocol.SHOW_NOTICES_KEY}|false\r\n",
            Encoding.ASCII);
        Announce(new BetterSavesOptions());
        _mod.BuildOptionsScreen();

        Assert.Equal(90, _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY).OptionValue);

        _mod.StartGame();
        AdvanceAndTick();

        Assert.Equal(new SliderReading(60, 60, "60", INTERVAL_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));
        Assert.Equal(new TickBoxReading(true, true), _mod.ReadTickBox(ModProtocol.SHOW_NOTICES_KEY));

        _mod.PressApply();

        Assert.False(File.Exists(_channel.SettingsFilePath));
    }

    [Fact]
    public void AChangeMadeWhileTheWatcherIsAwayIsKeptAndThePlayerIsWarned()
    {
        _mod.BuildOptionsScreen();
        _mod.StartGame();
        _mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);

        _mod.PressApply();

        Assert.Contains("sending the new settings", _mod.Draw(), StringComparison.Ordinal);

        AdvanceAndTick(SETTINGS_ANSWER_TIMEOUT_MILLISECONDS);

        Assert.Contains("NOT taken the new settings", _mod.Draw(), StringComparison.Ordinal);
        Assert.Equal(40, ReadChange().ApplyTo(new BetterSavesOptions()).MaxBackupCount);
    }

    [Fact]
    public void AChangeThatWaitsForTheWatcherSurvivesARestartOfTheGameAndTakesTheNextOneAlong()
    {
        Announce(new BetterSavesOptions());
        _mod.BuildOptionsScreen();
        _mod.StartGame();
        _mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        _mod.PressApply();
        long firstRevision = ReadChange().Revision;

        // The game is closed and started again, and reads back the option values it saved.
        _nowUnixMilliseconds += TIME_BETWEEN_TWO_RUNS_OF_THE_GAME_MILLISECONDS;
        ModScriptHost restartedMod = CreateMod();
        restartedMod.BuildOptionsScreen();
        restartedMod.StartGame();
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        restartedMod.Tick();

        // The watcher's file still holds what it said before the first change.
        Assert.Equal(40, restartedMod.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY).OptionValue);

        restartedMod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        restartedMod.PressApply();
        ModSettingsChange change = ReadChange();
        BetterSavesOptions changedOptions = change.ApplyTo(new BetterSavesOptions());

        Assert.True(change.Revision > firstRevision);
        Assert.Equal(40, changedOptions.MaxBackupCount);
        Assert.Equal(CHOSEN_INTERVAL_SECONDS, changedOptions.BackupIntervalSeconds);
    }

    [Fact]
    public void AChangeGetsAHigherNumberThanTheWatcherHasEvenWhenTheClockDoesNot()
    {
        long watcherRevision = _nowUnixMilliseconds + TIME_BETWEEN_TWO_RUNS_OF_THE_GAME_MILLISECONDS;
        StartSaveWithOptionsScreen(new BetterSavesOptions { ModSettingsRevision = watcherRevision });
        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);

        _mod.PressApply();

        Assert.Equal(watcherRevision + 1, ReadChange().Revision);
    }

    [Fact]
    public void TheMainMenuKeepsThePageInStepAndSendsChangesButSpeaksForNoSave()
    {
        Announce(new BetterSavesOptions { BackupIntervalSeconds = 70 }, requestId: 77);
        _mod.BuildOptionsScreen();

        AdvanceAndTickInMainMenu();
        AdvanceAndTickInMainMenu();

        Assert.Equal(new SliderReading(70, 70, "70", INTERVAL_SLIDER_MAXIMUM), _mod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));
        Assert.False(File.Exists(_channel.ReportFilePath));
        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);

        _mod.MoveSlider(ModProtocol.BACKUP_INTERVAL_KEY, CHOSEN_INTERVAL_SECONDS);
        _mod.PressApply();

        Assert.Equal(CHOSEN_INTERVAL_SECONDS, ReadChange().ApplyTo(new BetterSavesOptions()).BackupIntervalSeconds);
    }

    [Fact]
    public void BackAtTheMainMenuTheModNoLongerSpeaksForTheSave()
    {
        _mod.StartGame();
        long lastReportUnixMilliseconds = ReadReport().ReportUnixMilliseconds;

        // The player quits to the main menu, and the watcher asks for a full save a moment later.
        Announce(new BetterSavesOptions(), requestId: 77);
        AdvanceAndTickInMainMenu(REPORT_STEP_MILLISECONDS);
        AdvanceAndTickInMainMenu(REPORT_STEP_MILLISECONDS);

        Assert.Equal(lastReportUnixMilliseconds, ReadReport().ReportUnixMilliseconds);
        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
    }

    [Fact]
    public void AGameWithoutAnOptionsPageStillAnswersTheWatcher()
    {
        ModScriptHost modInOlderGame = CreateMod(ModOptionsPage.None);

        Assert.True(_mod.HasOptionsSection);
        Assert.False(modInOlderGame.HasOptionsSection);

        modInOlderGame.StartGame();
        Announce(new BetterSavesOptions { BackupIntervalSeconds = 70 }, requestId: 77);

        for (int frameNumber = 0; frameNumber <= modInOlderGame.LiveSaveFrameCount; frameNumber++)
        {
            _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
            modInOlderGame.Tick();
        }

        Assert.Equal(77, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
    }

    [Fact]
    public void AProblemOnTheOptionsPageStopsNeitherTheSavesNorTheGamesOwnApply()
    {
        _mod.BuildOptionsScreen();
        _mod.StartGame();
        _mod.BreakOptionsPage();

        // The watcher announces a value the page would have to show, and asks for a save.
        Announce(new BetterSavesOptions { BackupIntervalSeconds = 70 }, requestId: 77);

        for (int frameNumber = 0; frameNumber <= _mod.LiveSaveFrameCount; frameNumber++)
        {
            AdvanceAndTick();
        }

        Assert.Equal(77, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);

        _mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        _mod.PressApply();

        Assert.Equal(40, ReadChange().ApplyTo(new BetterSavesOptions()).MaxBackupCount);
    }

    [Fact]
    public void AnEarlierHelperWithTheGameSavesOffIsToldOnceToTurnThemOn()
    {
        AnnounceWithTheGameSavesOff(new BetterSavesOptions());
        _mod.BuildOptionsScreen();
        _mod.StartGame();
        AdvanceAndTick();
        long revision = ReadChange().Revision;

        Assert.Contains($"\n{ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY}=1\n", File.ReadAllText(_channel.SettingsFilePath), StringComparison.Ordinal);
        Assert.Null(_mod.Draw());

        // A helper that takes the change and still says off must not be told again and again.
        AnnounceWithTheGameSavesOff(new BetterSavesOptions { ModSettingsRevision = revision });
        AdvanceAndTick();
        AdvanceAndTick();

        Assert.Equal(revision, ReadChange().Revision);
        Assert.False(ReadChange().HasSettings);
    }

    [Fact]
    public void AChangeOfThePlayerDoesNotReplaceTheWordToAnEarlierHelper()
    {
        AnnounceWithTheGameSavesOff(new BetterSavesOptions());
        _mod.BuildOptionsScreen();
        _mod.StartGame();
        AdvanceAndTick();
        long revision = ReadChange().Revision;

        _mod.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        _mod.PressApply();
        string settingsFileText = File.ReadAllText(_channel.SettingsFilePath);

        Assert.True(ReadChange().Revision > revision);
        Assert.Contains($"\n{ModProtocol.MAX_BACKUP_COUNT_KEY}=40\n", settingsFileText, StringComparison.Ordinal);
        Assert.Contains($"\n{ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY}=1\n", settingsFileText, StringComparison.Ordinal);
    }

    [Fact]
    public void AChangeThatAnEarlierModLeftBehindDoesNotStopThePageFromFollowing()
    {
        Directory.CreateDirectory(_workspace.Paths.ModChannelDirectoryPath);
        File.WriteAllText(
            _channel.SettingsFilePath,
            $"{ModProtocol.PROTOCOL_KEY}=1\n{ModProtocol.SETTINGS_REVISION_KEY}={_nowUnixMilliseconds}\n{ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY}=0\n{ModProtocol.TERMINATOR_KEY}=1\n");
        ModScriptHost updatedMod = CreateMod();
        Announce(new BetterSavesOptions { BackupIntervalSeconds = 70 });

        updatedMod.BuildOptionsScreen();
        updatedMod.StartGame();
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        updatedMod.Tick();

        Assert.Equal(new SliderReading(70, 70, "70", INTERVAL_SLIDER_MAXIMUM), updatedMod.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));
    }

    [Fact]
    public void TheLineOfTheSettingThatIsGoneDoesNotStickToTheLineOfAnotherMod() => AssertOldLineGoesAlone(_mod);

    [InstalledGameFact]
    public void TheLineOfTheSettingThatIsGoneDoesNotStickInTheInstalledGameEither() =>
        AssertOldLineGoesAlone(CreateMod(ModOptionsPage.GameScript, InstalledGame.FindModOptionsScriptPath()));

    [InstalledGameFact]
    public void TheModWorksWithTheOptionsScriptOfTheInstalledGame()
    {
        string gameScriptPath = InstalledGame.FindModOptionsScriptPath() ?? throw new InvalidOperationException("The game was not found.");
        ModScriptHost modInRealGame = CreateMod(ModOptionsPage.GameScript, gameScriptPath);
        Announce(new BetterSavesOptions { BackupIntervalSeconds = 3600 });

        modInRealGame.BuildOptionsScreen();
        modInRealGame.StartGame();
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        modInRealGame.Tick();

        Assert.True(modInRealGame.HasOptionsSection);
        Assert.Equal(new SliderReading(3600, 3600, "3600", 3600), modInRealGame.ReadSlider(ModProtocol.BACKUP_INTERVAL_KEY));
        Assert.Equal(new SliderReading(50, 50, "50", BACKUP_COUNT_SLIDER_MAXIMUM), modInRealGame.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY));

        modInRealGame.MoveSlider(ModProtocol.MAX_BACKUP_COUNT_KEY, 40);
        modInRealGame.SetTickBox(ModProtocol.SHOW_NOTICES_KEY, false);

        modInRealGame.PressApply();
        string settingsFileText = File.ReadAllText(_channel.SettingsFilePath);
        string savedOptionsText = File.ReadAllText(Path.Combine(_luaDirectoryPath, ModScriptHost.SAVED_OPTIONS_FILE_NAME));
        BetterSavesOptions changedOptions = ReadChange().ApplyTo(new BetterSavesOptions());

        Assert.Equal(40, changedOptions.MaxBackupCount);
        Assert.False(changedOptions.ShowInGameNotices);
        Assert.DoesNotContain(ModProtocol.BACKUP_INTERVAL_KEY, settingsFileText, StringComparison.Ordinal);
        Assert.Contains($"slider|{ModScriptHost.MOD_OPTIONS_SECTION_ID}|{ModProtocol.MAX_BACKUP_COUNT_KEY}|40", savedOptionsText, StringComparison.Ordinal);
        Assert.Contains($"tickbox|{ModScriptHost.MOD_OPTIONS_SECTION_ID}|{ModProtocol.SHOW_NOTICES_KEY}|false", savedOptionsText, StringComparison.Ordinal);

        // The next time the game starts, its own script gives the values back.
        ModScriptHost modAfterRestart = CreateMod(ModOptionsPage.GameScript, gameScriptPath);
        modAfterRestart.BuildOptionsScreen();

        Assert.Equal(40, modAfterRestart.ReadSlider(ModProtocol.MAX_BACKUP_COUNT_KEY).OptionValue);
        Assert.False(modAfterRestart.ReadTickBox(ModProtocol.SHOW_NOTICES_KEY).OptionValue);
    }

    private static void AssertIsMarked(string? text)
    {
        Assert.NotNull(text);
        Assert.DoesNotContain(GameTranslation.RemoveMarkedTexts(text), static letter => char.IsLetter(letter));
    }

    private ModScriptHost CreateMod(ModOptionsPage optionsPage = ModOptionsPage.StandIn, string? gameModOptionsScriptPath = null, GameTranslation? translation = null) =>
        new(_luaDirectoryPath, () => _nowUnixMilliseconds, optionsPage, gameModOptionsScriptPath, translation: translation);

    /// <summary>
    /// The game writes the lines of mods that are not loaded without a line break.
    /// </summary>
    private void AssertOldLineGoesAlone(ModScriptHost mod)
    {
        const string LINE_OF_ANOTHER_MOD = "tickbox|AnotherMod|itsOnlySwitch|true";
        string savedOptionsFilePath = Path.Combine(_luaDirectoryPath, ModScriptHost.SAVED_OPTIONS_FILE_NAME);
        File.WriteAllText(
            savedOptionsFilePath,
            $"tickbox|{ModScriptHost.MOD_OPTIONS_SECTION_ID}|{ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY}|false\r\n{LINE_OF_ANOTHER_MOD}\r\n",
            Encoding.ASCII);

        mod.BuildOptionsScreen();
        mod.PressApply();
        string savedOptionsText = File.ReadAllText(savedOptionsFilePath);

        Assert.DoesNotContain(ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY, savedOptionsText, StringComparison.Ordinal);
        Assert.EndsWith($"\r\n{LINE_OF_ANOTHER_MOD}", savedOptionsText, StringComparison.Ordinal);
    }

    private void AnnounceWithTheGameSavesOff(BetterSavesOptions settings)
    {
        Announce(settings);
        string announcement = File.ReadAllText(_channel.AnnouncementFilePath);
        string earlierAnnouncement = announcement.Replace(
            $"\n{ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY}=1\n",
            $"\n{ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY}=0\n",
            StringComparison.Ordinal);

        Assert.NotEqual(announcement, earlierAnnouncement);
        File.WriteAllText(_channel.AnnouncementFilePath, earlierAnnouncement);
    }

    /// <summary>
    /// Loads a save in the game's own order, the options screen first, then the mod, then the frames.
    /// </summary>
    private void StartSaveWithOptionsScreen(BetterSavesOptions watcherSettings, bool? startsWithWindows = null)
    {
        Announce(watcherSettings, startsWithWindows: startsWithWindows);
        _mod.BuildOptionsScreen();
        _mod.StartGame();
        AdvanceAndTick();
    }

    private void Announce(
        BetterSavesOptions settings,
        long requestId = 0,
        long noticeId = 0,
        string noticeText = "",
        ModNoticeKind noticeKind = ModNoticeKind.Info,
        bool? startsWithWindows = null)
    {
        bool wasWritten = _channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            HeartbeatUnixMilliseconds = _nowUnixMilliseconds,
            Settings = settings,
            StartsWithWindows = startsWithWindows,
            RequestId = requestId,
            RequestUnixMilliseconds = _nowUnixMilliseconds,
            NoticeId = noticeId,
            NoticeKind = noticeKind,
            NoticeText = noticeText
        });

        Assert.True(wasWritten);
    }

    private void AdvanceAndTick(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _nowUnixMilliseconds += milliseconds;
        _mod.Tick();
    }

    private void AdvanceAndTickInMainMenu(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _nowUnixMilliseconds += milliseconds;
        _mod.FrontEndTick();
    }

    private ModSettingsChange ReadChange()
    {
        ModSettingsChange? change = _channel.TryReadSettingsChange();

        Assert.NotNull(change);
        return change;
    }

    private ModReport ReadReport()
    {
        ModReport? report = _channel.TryReadReport();

        Assert.NotNull(report);
        return report;
    }
}
