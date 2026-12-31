using System.Text;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModScriptTests : IDisposable
{
    private const long START_UNIX_MILLISECONDS = 1_795_000_000_000;
    private const string LUA_DIRECTORY_NAME = "Lua";
    private const string NOTICE_TEXT = "Better Saves: backup 05:45 (live save)";
    private const string WARNING_TEXT = "Better Saves: BACKUP FAILED. See the watcher log.";

    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";

    private const string BACKING_UP_TEXT = "Backing up...";

    private const int SPIFFO_PUSH_MILLISECONDS = 640;
    // Three pushes, since the mod's 1.4 s lasts until the end of the push he is in.
    private const int SPIFFO_LEAST_PACKING_MILLISECONDS = 1_920;
    private const int SPIFFO_HOP_MILLISECONDS = 380;
    private const int SPIFFO_LANDING_MILLISECONDS = 80;
    private const int SPIFFO_DONE_MILLISECONDS = 2_000;
    private const int SPIFFO_FADE_MILLISECONDS = 800;
    // A little longer than the mod's 90 s wait for word of the backup.
    private const int SPIFFO_GIVE_UP_MILLISECONDS = 91_000;

    private const double SPIFFO_HOP_HEIGHT = 7;
    private const int SPIFFO_SPECKS_PER_PUSH = 4;
    private const double SPECK_REACH = 16;

    // The game's version line, as ISVersionWaterMark.lua places it.
    private const double VERSION_LINE_TOP = ModScriptHost.SCREEN_HEIGHT - ModScriptHost.FONT_HEIGHT - 15;
    private const double VERSION_TEXT_END = ModScriptHost.SCREEN_WIDTH - 14;

    private const double MOODLE_SIZE_AT_1X = 48;

    // The host measures Spiffo in whole dots of his picture, and the mod in shares of it.
    private const double SIZE_TOLERANCE = 0.5;

    private const double SAME_PLACE_TOLERANCE = 0.1;

    private const double UPRIGHT_TOLERANCE_DEGREES = 1e-9;

    // Enough frames for Spiffo to have faded in.
    private const int SPIFFO_FRAMES_TO_SHOW = 12;

    // Each is a little longer than the wait it has to outlast in the mod script.
    private const int POLL_STEP_MILLISECONDS = 600;
    private const int REPORT_STEP_MILLISECONDS = 5_100;
    private const int NOTICE_LIFETIME_MILLISECONDS = 6_100;
    private const int GIVEN_UP_REQUEST_AGE_MILLISECONDS = 61_000;
    private const int FRAME_WATCH_MILLISECONDS = 2_600;
    private const int STEADY_SECONDS_MILLISECONDS = 3_100;

    private const int FRAME_MILLISECONDS = 16;

    private const int BACKUP_INTERVAL_MILLISECONDS = 60_000;

    private const int SHORT_PLAY_MILLISECONDS = 5_000;

    private const int PAUSE_SETTLE_MILLISECONDS = 2_000;

    private const int FIRST_PICTURE_DELAY_MILLISECONDS = 1_000;

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly ModScriptHost _mod;
    private long _nowUnixMilliseconds = START_UNIX_MILLISECONDS;

    public ModScriptTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _mod = new ModScriptHost(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _nowUnixMilliseconds);
        _workspace.WriteSaveFile(BackupVerifier.SAVE_PICTURE_ENTRY_NAME, [1]);
    }

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void TheFirstReportTellsTheWatcherWhichSaveIsLoaded()
    {
        _mod.StartGame();

        ModReport report = ReadReport();

        Assert.Equal(_workspace.Identity, report.Identity);
        Assert.Equal(PlayerState.Alive, report.PlayerState);
        Assert.Equal(START_UNIX_MILLISECONDS, report.ReportUnixMilliseconds);
        Assert.False(string.IsNullOrEmpty(report.SessionId));
        Assert.False(string.IsNullOrEmpty(report.ModVersion));
        Assert.Equal(0, report.LastRequestId);
        Assert.Equal(SaveReply.None, report.LastRequestReply);
        Assert.Equal(ModScriptHost.GAME_VERSION, report.Game.GameVersion);
        Assert.Equal(ModScriptHost.GAME_DATE_TEXT, report.Game.GameDateText);
        Assert.Equal($"{ModScriptHost.CHARACTER_FORENAME} {ModScriptHost.CHARACTER_SURNAME} (12 h, 214 kills, healthy)", report.Game.CharacterName);
        Assert.Equal(ModScriptHost.HOURS_SURVIVED, report.Game.HoursSurvived);
        Assert.Null(report.Game.FullSaveDurationMilliseconds);
        Assert.Null(report.LastLiveSave);
    }

    [Theory]
    [InlineData(100, false, false, "healthy")]
    // The game shows nothing in the corner for so small a loss.
    [InlineData(80, false, false, "healthy")]
    [InlineData(97, true, false, "a little hurt")]
    [InlineData(79.9, false, false, "a little hurt")]
    [InlineData(60, false, false, "a little hurt")]
    [InlineData(59.9, true, false, "injured")]
    [InlineData(39.9, true, false, "severe injuries")]
    [InlineData(24.9, true, false, "critical injuries")]
    [InlineData(0, true, true, "dead")]
    public void TheReportSaysHowTheCharacterIsInTheWordsOfTheGame(double health, bool hasInjury, bool isDead, string expectedCondition)
    {
        _mod.HoursSurvived = 219.9;
        _mod.ZombieKills = 5312;
        _mod.Health = health;
        _mod.HasInjury = hasInjury;
        _mod.IsPlayerDead = isDead;
        _mod.StartGame();

        Assert.Equal($"{ModScriptHost.CHARACTER_FORENAME} {ModScriptHost.CHARACTER_SURNAME} (219 h, 5312 kills, {expectedCondition})", ReadReport().Game.CharacterName);
    }

    [Theory]
    [InlineData(false, 0, null)]
    [InlineData(true, 1, CharacterInfection.Bite)]
    [InlineData(true, 0, CharacterInfection.Hidden)]

    // The player can switch off in the sandbox settings that a bite infects.
    [InlineData(false, 1, null)]
    public void TheReportSaysWhetherAnInfectionWillKillTheCharacterAndWhetherABiteShowsIt(bool isInfected, int bittenPartCount, CharacterInfection? expectedInfection)
    {
        _mod.IsInfected = isInfected;
        _mod.BittenPartCount = bittenPartCount;
        _mod.StartGame();

        Assert.Equal(expectedInfection, ReadReport().Game.Infection);
    }

    [Fact]
    public void ABiteIsReportedAtOnceAndNotWithTheNextRegularReport()
    {
        _mod.StartGame();
        AdvanceAndTick(REPORT_STEP_MILLISECONDS);
        _mod.IsInfected = true;
        _mod.BittenPartCount = 1;

        AdvanceAndTick();
        ModReport biteReport = ReadReport();
        AdvanceAndTick();

        Assert.Equal(CharacterInfection.Bite, biteReport.Game.Infection);
        Assert.Equal(biteReport.ReportUnixMilliseconds, ReadReport().ReportUnixMilliseconds);
    }

    [Theory]
    [InlineData("isInfected", null)]
    [InlineData("getNumPartsBitten", CharacterInfection.Hidden)]
    public void AGameWithoutOneOfTheCallsAboutTheInfectionStillGetsItsReport(string missingFunctionName, CharacterInfection? expectedInfection)
    {
        _mod.IsInfected = true;
        _mod.BittenPartCount = 1;
        _mod.Evaluate(
            $$"""
            local getPlayerOfTheGame = getPlayer
            getPlayer = function()
                local player = getPlayerOfTheGame()
                local bodyDamage = player:getBodyDamage()
                bodyDamage.{{missingFunctionName}} = nil
                player.getBodyDamage = function() return bodyDamage end
                return player
            end
            """);
        _mod.StartGame();
        ModReport report = ReadReport();

        Assert.Equal(expectedInfection, report.Game.Infection);
        Assert.Equal(PlayerState.Alive, report.PlayerState);
    }

    [Theory]
    [InlineData("getHoursSurvived")]
    [InlineData("getZombieKills")]
    [InlineData("getBodyDamage")]
    public void AGameWithoutOneOfTheNumbersStillReportsTheName(string missingFunctionName)
    {
        _mod.Evaluate(
            $$"""
            local getPlayerOfTheGame = getPlayer
            getPlayer = function()
                local player = getPlayerOfTheGame()
                player.{{missingFunctionName}} = nil
                return player
            end
            """);
        _mod.StartGame();

        Assert.Equal($"{ModScriptHost.CHARACTER_FORENAME} {ModScriptHost.CHARACTER_SURNAME}", ReadReport().Game.CharacterName);
    }

    [Fact]
    public void ARequestIsAnsweredWithALiveSaveWrittenOnePartPerFrameAndOnlyOnce()
    {
        const long REQUEST_ID = 1_795_000_000_123;
        const int BACKGROUND_PART_MILLISECONDS = 3;

        _mod.StartGame();
        SlowDownPart(ModScriptHost.LIVE_SAVE_BACKGROUND_PART, BACKGROUND_PART_MILLISECONDS);
        Announce(requestId: REQUEST_ID);

        // The frame that takes the request writes nothing yet.
        AdvanceAndTick();
        long requestTakenUnixMilliseconds = _nowUnixMilliseconds;

        Assert.Empty(_mod.SavedLiveSaveParts);

        for (int frameNumber = 1; frameNumber < _mod.LiveSaveFrameCount; frameNumber++)
        {
            TickFrame();

            Assert.Equal(frameNumber, _mod.SavedLiveSaveParts.Count);
            Assert.Equal(0, ReadReport().LastRequestId);
        }

        TickFrame();
        ModReport report = ReadReport();
        LiveSaveCost? liveSave = report.LastLiveSave;

        Assert.Equal(
            ["farming", "traps", ModScriptHost.LIVE_SAVE_RADIO_PART, ModScriptHost.LIVE_SAVE_FISHING_PART, ModScriptHost.LIVE_SAVE_BACKGROUND_PART],
            _mod.SavedLiveSaveParts);
        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Equal(REQUEST_ID, report.LastRequestId);
        Assert.Equal(SaveReply.SavedLive, report.LastRequestReply);
        Assert.Equal(0, report.LastFullSaveUnixMilliseconds);
        Assert.NotNull(liveSave);
        Assert.Equal(REQUEST_ID, liveSave.RequestId);
        Assert.Equal(_nowUnixMilliseconds, liveSave.FinishedUnixMilliseconds);
        Assert.Equal(_nowUnixMilliseconds - requestTakenUnixMilliseconds, liveSave.DurationMilliseconds);
        Assert.Equal(_mod.LiveSaveFrameCount, liveSave.PartCount);
        Assert.Equal(ModScriptHost.LIVE_SAVE_BACKGROUND_PART, liveSave.LongestPartName);
        Assert.Equal(BACKGROUND_PART_MILLISECONDS, liveSave.LongestPartMilliseconds);
        Assert.Empty(liveSave.FailedPartNames);
        Assert.False(liveSave.HasFrames);

        // The request stays in the watcher's file until the next one.
        AdvanceAndTick();
        AdvanceAndTick(REPORT_STEP_MILLISECONDS);

        Assert.Equal(_mod.LiveSaveFrameCount, _mod.SavedLiveSaveParts.Count);
        Assert.Equal(REQUEST_ID, ReadReport().LastRequestId);
    }

    [Fact]
    public void TheFramesAroundALiveSaveAreReportedOnceTheyHaveBeenWatched()
    {
        const int SLOW_PART_MILLISECONDS = 40;

        _mod.StartGame();
        TickFramesFor(STEADY_SECONDS_MILLISECONDS);
        SlowDownPart(ModScriptHost.LIVE_SAVE_BACKGROUND_PART, SLOW_PART_MILLISECONDS);
        Announce(requestId: 77);

        TickFramesFor(POLL_STEP_MILLISECONDS);
        LiveSaveCost? answeredLiveSave = ReadReport().LastLiveSave;

        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
        Assert.NotNull(answeredLiveSave);
        Assert.False(answeredLiveSave.HasFrames);

        TickFramesFor(FRAME_WATCH_MILLISECONDS);
        LiveSaveCost? watchedLiveSave = ReadReport().LastLiveSave;

        Assert.NotNull(watchedLiveSave);
        Assert.True(watchedLiveSave.HasFrames);
        Assert.Equal(FRAME_MILLISECONDS, watchedLiveSave.LongestFrameBeforeMilliseconds);
        Assert.Equal(FRAME_MILLISECONDS + SLOW_PART_MILLISECONDS, watchedLiveSave.LongestFrameDuringMilliseconds);
    }

    [Fact]
    public void APartThatFailsIsReportedAndTheLiveSaveGoesOn()
    {
        _mod.StartGame();
        _mod.FailingLiveSavePart = ModScriptHost.LIVE_SAVE_RADIO_PART;
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();
        ModReport report = ReadReport();

        Assert.Equal(SaveReply.SavedLive, report.LastRequestReply);
        Assert.Equal([ModScriptHost.LIVE_SAVE_RADIO_PART], report.LastLiveSave?.FailedPartNames);
        Assert.Equal(
            ["farming", "traps", ModScriptHost.LIVE_SAVE_FISHING_PART, ModScriptHost.LIVE_SAVE_BACKGROUND_PART],
            _mod.SavedLiveSaveParts);
    }

    [Fact]
    public void ALiveSaveWithoutTheBackgroundSaveIsAnsweredAsFailed()
    {
        _mod.StartGame();
        _mod.FailingLiveSavePart = ModScriptHost.LIVE_SAVE_BACKGROUND_PART;
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();
        ModReport report = ReadReport();

        Assert.Equal(77, report.LastRequestId);
        Assert.Equal(SaveReply.Failed, report.LastRequestReply);
        Assert.Equal("failed:background", report.LastRequestResultText);
    }

    [Fact]
    public void AGameWithoutTheSystemsOfWorldObjectsStillGetsALiveSave()
    {
        _mod.GlobalObjectSystemNames = [];
        _mod.StartGame();
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
        Assert.Equal(
            [ModScriptHost.LIVE_SAVE_RADIO_PART, ModScriptHost.LIVE_SAVE_FISHING_PART, ModScriptHost.LIVE_SAVE_BACKGROUND_PART],
            _mod.SavedLiveSaveParts);
    }

    [Fact]
    public void ALiveSaveHasTheGameWriteEveryLoadedCarAFewPerFrameBeforeAnythingElse()
    {
        const int VEHICLE_COUNT = 12;
        int[] vehicleIds = [.. Enumerable.Range(1, VEHICLE_COUNT)];
        _mod.LoadedVehicleIds = vehicleIds;
        _mod.StartGame();
        Announce(requestId: 77);

        AdvanceAndTick();
        TickFrame();

        Assert.Equal([.. vehicleIds.Take(ModScriptHost.VEHICLES_PER_FRAME).Select(WrittenVehicle)], _mod.SavedLiveSaveParts);

        TickFrames(_mod.LiveSaveFrameCount - 1);
        ModReport report = ReadReport();

        Assert.Equal(
            [
                .. vehicleIds.Select(WrittenVehicle),
                "farming",
                "traps",
                ModScriptHost.LIVE_SAVE_RADIO_PART,
                ModScriptHost.LIVE_SAVE_FISHING_PART,
                ModScriptHost.LIVE_SAVE_BACKGROUND_PART
            ],
            _mod.SavedLiveSaveParts);
        Assert.Equal(SaveReply.SavedLive, report.LastRequestReply);
        Assert.NotNull(report.LastLiveSave);
        Assert.Equal(_mod.LiveSaveFrameCount, report.LastLiveSave.PartCount);
        Assert.Empty(report.LastLiveSave.FailedPartNames);
    }

    [Fact]
    public void ACarThatLeavesTheWorldDuringALiveSaveIsNotWrittenBack()
    {
        // The second share of cars and the five other parts.
        const int REMAINING_FRAME_COUNT = 6;
        const int LEAVING_VEHICLE_ID = 7;

        _mod.LoadedVehicleIds = [1, 2, 3, 4, 5, 6, LEAVING_VEHICLE_ID];
        _mod.StartGame();
        Announce(requestId: 77);
        AdvanceAndTick();
        TickFrame();

        // Its piece of the map is unloaded after the first five cars were written.
        _mod.VehicleIdsRemovedFromWorld.Add(LEAVING_VEHICLE_ID);
        TickFrames(REMAINING_FRAME_COUNT);

        Assert.Contains(WrittenVehicle(6), _mod.SavedLiveSaveParts);
        Assert.DoesNotContain(WrittenVehicle(LEAVING_VEHICLE_ID), _mod.SavedLiveSaveParts);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
    }

    [Fact]
    public void ACarThatCannotBeWrittenIsReportedAndTheOthersAreWritten()
    {
        _mod.LoadedVehicleIds = [1, 2, 3];
        _mod.FailingLiveSavePart = WrittenVehicle(2);
        _mod.StartGame();
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();
        ModReport report = ReadReport();

        Assert.Equal(SaveReply.SavedLive, report.LastRequestReply);
        Assert.Equal([ModScriptHost.LIVE_SAVE_VEHICLES_PART], report.LastLiveSave?.FailedPartNames);
        Assert.Contains(WrittenVehicle(1), _mod.SavedLiveSaveParts);
        Assert.Contains(WrittenVehicle(3), _mod.SavedLiveSaveParts);
    }

    [Fact]
    public void ALiveSaveGoesOnWhenTheGameCannotListItsCars()
    {
        _mod.IsVehicleListBroken = true;
        _mod.StartGame();
        Announce(requestId: 77);

        // The part for the cars still takes its frame, in which it fails.
        AdvanceAndTick();
        TickFrames(_mod.LiveSaveFrameCount + 1);
        ModReport report = ReadReport();

        Assert.Equal(SaveReply.SavedLive, report.LastRequestReply);
        Assert.Equal([ModScriptHost.LIVE_SAVE_VEHICLES_PART], report.LastLiveSave?.FailedPartNames);
        Assert.Equal(
            ["farming", "traps", ModScriptHost.LIVE_SAVE_RADIO_PART, ModScriptHost.LIVE_SAVE_FISHING_PART, ModScriptHost.LIVE_SAVE_BACKGROUND_PART],
            _mod.SavedLiveSaveParts);
    }

    [Fact]
    public void ARequestThatComesDuringALiveSaveIsTakenOnceThatOneIsAnswered()
    {
        _mod.StartGame();
        Announce(requestId: 77);
        AdvanceAndTick();
        TickFrame();

        Announce(requestId: 78);
        AdvanceAndTick();

        Assert.Equal(2, _mod.SavedLiveSaveParts.Count);

        TickFrames(_mod.LiveSaveFrameCount - 2);

        Assert.Equal(77, ReadReport().LastRequestId);

        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(78, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
        Assert.Equal(_mod.LiveSaveFrameCount * 2, _mod.SavedLiveSaveParts.Count);
    }

    [Fact]
    public void ALiveSaveUnderWayEndsWhenTheGameLeavesTheSave()
    {
        _mod.StartGame();
        Announce(requestId: 77);
        AdvanceAndTick();
        TickFrame();

        _mod.FrontEndTick();
        _mod.FrontEndTick();

        Assert.Single(_mod.SavedLiveSaveParts);
        Assert.Equal(0, ReadReport().LastRequestId);
    }

    [Fact]
    public void ASleepingCharacterGetsTheGamesFullSaveOncePerIntervalBetweenBackups()
    {
        const int SAVE_DURATION_MILLISECONDS = 180;
        const int HALF_THE_INTERVAL_MILLISECONDS = BACKUP_INTERVAL_MILLISECONDS / 2;

        _mod.StartGame();
        _mod.IsPlayerAsleep = true;
        _mod.OnSaveGame = () => _nowUnixMilliseconds += SAVE_DURATION_MILLISECONDS;
        Announce(requestId: 77);

        AdvanceAndTick();
        ModReport report = ReadReport();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(SaveReply.SavedFull, report.LastRequestReply);
        Assert.True(report.WasLastFullSaveRequested);
        Assert.Equal(_nowUnixMilliseconds, report.LastFullSaveUnixMilliseconds);
        Assert.Equal(SAVE_DURATION_MILLISECONDS, report.Game.FullSaveDurationMilliseconds);

        // Half an interval later he is still asleep, and the game does not stop again so soon.
        _nowUnixMilliseconds += HALF_THE_INTERVAL_MILLISECONDS;
        Announce(requestId: 78);
        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);

        _nowUnixMilliseconds += HALF_THE_INTERVAL_MILLISECONDS;
        Announce(requestId: 79);
        AdvanceAndTick();

        Assert.Equal(2, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedFull, ReadReport().LastRequestReply);
    }

    [Fact]
    public void APauseOfTwoSecondsGetsTheGamesFullSaveAndTheWatcherIsToldAtOnce()
    {
        _mod.StartGame();
        Play();
        _mod.IsPausedByKey = true;

        // The first look sees the pause, and just short of two seconds later it does not count yet.
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS - POLL_STEP_MILLISECONDS);

        Assert.False(ReadReport().IsFullSaveWelcome);

        AdvanceAndTick();
        ModReport momentReport = ReadReport();

        Assert.True(momentReport.IsFullSaveWelcome);
        Assert.Equal(_nowUnixMilliseconds, momentReport.ReportUnixMilliseconds);

        Announce(requestId: 77);
        AdvanceAndTick();
        ModReport answerReport = ReadReport();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(SaveReply.SavedFull, answerReport.LastRequestReply);
        Assert.True(answerReport.WasLastFullSaveRequested);
        Assert.False(answerReport.IsFullSaveWelcome);
    }

    [Fact]
    public void ThePauseMenuCountsAsAPauseButTheWorldMapDoesNot()
    {
        _mod.StartGame();
        Play();

        _mod.IsWorldMapOpen = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS + POLL_STEP_MILLISECONDS);
        Announce(requestId: 77);
        AdvanceAndAnswerWithLiveSave();

        Assert.False(ReadReport().IsFullSaveWelcome);
        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);

        _mod.IsWorldMapOpen = false;
        _mod.IsPauseMenuOpen = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);
        Announce(requestId: 78);
        AdvanceAndTick();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedFull, ReadReport().LastRequestReply);
    }

    [Fact]
    public void AQuickPauseIsNotCaughtByTheFullSave()
    {
        _mod.StartGame();
        Play();
        _mod.IsPausedByKey = true;
        AdvanceAndTick();

        Announce(requestId: 77);
        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);

        // Going on and pausing again starts the two seconds over.
        _mod.IsPausedByKey = false;
        AdvanceAndTick();
        _mod.IsPausedByKey = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS - POLL_STEP_MILLISECONDS);

        Assert.False(ReadReport().IsFullSaveWelcome);
    }

    [Fact]
    public void EveryPauseAfterPlayingGetsOneFullSaveHoweverLongItLasts()
    {
        const int THREE_MINUTES_MILLISECONDS = 180_000;

        _mod.StartGame();
        Play();
        _mod.IsPausedByKey = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);
        Announce(requestId: 77);
        AdvanceAndTick();

        Assert.Equal(1, _mod.SaveGameCallCount);

        // Three minutes into the same pause nothing has happened in the game, so a backup gets the live save.
        AdvanceAndTick(THREE_MINUTES_MILLISECONDS);
        Announce(requestId: 78);
        AdvanceAndAnswerWithLiveSave();

        Assert.False(ReadReport().IsFullSaveWelcome);
        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);

        // A few seconds of play, then the pause menu, and the next full save comes at once.
        Play(SHORT_PLAY_MILLISECONDS);
        _mod.IsPauseMenuOpen = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);

        Assert.True(ReadReport().IsFullSaveWelcome);

        Announce(requestId: 79);
        AdvanceAndTick();

        Assert.Equal(2, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedFull, ReadReport().LastRequestReply);
    }

    [Fact]
    public void ABackupThePlayerAsksForInAPauseIsAFullSaveEachTime()
    {
        _mod.StartGame();
        Play();
        _mod.IsPauseMenuOpen = true;
        AdvanceAndTick();

        // So soon after the pause began the mod makes no full save by itself.
        AskForBackup(requestId: 77);

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedFull, ReadReport().LastRequestReply);

        AnswerCommand();
        AskForBackup(requestId: 78);

        Assert.Equal(2, _mod.SaveGameCallCount);

        AnswerCommand();
        _mod.IsPauseMenuOpen = false;
        _mod.IsWorldMapOpen = true;
        AskForBackup(requestId: 79);

        Assert.Equal(3, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(79, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedFull, ReadReport().LastRequestReply);
    }

    [Fact]
    public void OnlyThePlayersOwnBackupInAPauseIsAFullSaveEachTime()
    {
        _mod.StartGame();
        Play();
        _mod.IsPauseMenuOpen = true;
        AdvanceAndTick();
        AskForBackup(requestId: 77);
        AnswerCommand();

        Announce(requestId: 78);
        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);

        // A player who asks and goes on at once is not stopped either.
        Play();
        AskForBackup(requestId: 79);
        TickFrames(_mod.LiveSaveFrameCount);

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(79, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
    }

    [Fact]
    public void TheWatcherIsToldAtOnceWhenTheGameIsPausedAndWhenItGoesOn()
    {
        _mod.StartGame();
        Play();

        Assert.False(ReadReport().IsGamePaused);

        // The game stands still behind the world map too.
        _mod.IsWorldMapOpen = true;
        AdvanceAndTick();

        Assert.True(ReadReport().IsGamePaused);
        Assert.Equal(_nowUnixMilliseconds, ReadReport().ReportUnixMilliseconds);

        Play();

        Assert.False(ReadReport().IsGamePaused);
        Assert.Equal(_nowUnixMilliseconds, ReadReport().ReportUnixMilliseconds);
    }

    [Fact]
    public void APauseGetsNoFullSaveUntilTheWorldHasRunSinceTheSaveWasWrittenInFull()
    {
        // Just loaded, what is on disk is the game as it stands.
        _mod.StartGame();
        _mod.IsPausedByKey = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);

        Assert.False(ReadReport().IsFullSaveWelcome);

        Play();
        _mod.IsPausedByKey = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);
        Announce(requestId: 77);
        AdvanceAndTick();

        Assert.Equal(1, _mod.SaveGameCallCount);

        // A look at the world map and back ends the pause and starts another, but the world stood still all along.
        _mod.IsWorldMapOpen = true;
        AdvanceAndTick();
        _mod.IsWorldMapOpen = false;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);

        Assert.False(ReadReport().IsFullSaveWelcome);
    }

    [Fact]
    public void APauseAfterWakingUpGetsAFullSaveOfItsOwn()
    {
        _mod.StartGame();
        _mod.IsPlayerAsleep = true;
        Announce(requestId: 77);
        AdvanceAndTick();

        Assert.Equal(1, _mod.SaveGameCallCount);

        // Awake for a few seconds and then paused, so the full save of the sleep does not hold what happened since.
        _mod.IsPlayerAsleep = false;
        Play(SHORT_PLAY_MILLISECONDS);
        _mod.IsPausedByKey = true;
        AdvanceAndTick();
        AdvanceAndTick(PAUSE_SETTLE_MILLISECONDS);
        Announce(requestId: 78);
        AdvanceAndTick();

        Assert.Equal(2, _mod.SaveGameCallCount);
        Assert.Equal(SaveReply.SavedFull, ReadReport().LastRequestReply);
    }

    [Fact]
    public void ARequestThatIsWaitingWhenTheSaveLoadsIsTakenAtOnce()
    {
        Announce(requestId: 77);

        _mod.StartGame();
        TickFrames(_mod.LiveSaveFrameCount);

        Assert.Equal(77, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
    }

    [Fact]
    public void ANewGameIsSavedInFullOnceItsSurvivorIsDrawnSoThatItHasAPicture()
    {
        const int SAVE_DURATION_MILLISECONDS = 900;
        const int SLOW_START_MILLISECONDS = 5_000;

        _mod.OnSaveGame = () => _nowUnixMilliseconds += SAVE_DURATION_MILLISECONDS;
        Announce();
        StartNewGame();
        _nowUnixMilliseconds += SLOW_START_MILLISECONDS;
        TickFrame();
        TickFramesFor(FIRST_PICTURE_DELAY_MILLISECONDS - FRAME_MILLISECONDS);

        Assert.Equal(0, _mod.SaveGameCallCount);

        TickFrame();
        ModReport report = ReadReport();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(_nowUnixMilliseconds, report.LastFullSaveUnixMilliseconds);
        Assert.Equal(SAVE_DURATION_MILLISECONDS, report.Game.FullSaveDurationMilliseconds);

        Play(REPORT_STEP_MILLISECONDS);
        TickUntilTheFirstPicture();

        Assert.Equal(1, _mod.SaveGameCallCount);
    }

    [Fact]
    public void AClockSetBackDoesNotKeepANewGameFromItsPicture()
    {
        const int ONE_HOUR_MILLISECONDS = 3_600_000;

        Announce();
        StartNewGame();
        TickFrame();
        _nowUnixMilliseconds -= ONE_HOUR_MILLISECONDS;
        TickFrame();

        Assert.Equal(1, _mod.SaveGameCallCount);
    }

    [Fact]
    public void AGameThatHasAPictureIsNotSavedWhenItStarts()
    {
        Announce();
        _mod.StartGame();
        TickUntilTheFirstPicture();

        Assert.Equal(0, _mod.SaveGameCallCount);
    }

    [Fact]
    public void ANewGameHasItsPictureWhenTheWatcherIsHeardOnlyAfterItsStart()
    {
        StartNewGame();
        TickFrame();
        Announce();
        TickFramesFor(FIRST_PICTURE_DELAY_MILLISECONDS);

        Assert.Equal(1, _mod.SaveGameCallCount);
    }

    [Fact]
    public void ANewGameIsNotSavedWhenItStartsWithoutARunningWatcher()
    {
        StartNewGame();
        TickUntilTheFirstPicture();

        Assert.Equal(0, _mod.SaveGameCallCount);
    }

    [Fact]
    public void ARequestThatIsWaitingWhenANewGameStartsIsTakenAfterItsFirstPicture()
    {
        Announce(requestId: 77);
        StartNewGame();
        TickUntilTheFirstPicture();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(0, ReadReport().LastRequestId);

        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(1, _mod.SaveGameCallCount);
        Assert.Equal(77, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
    }

    [Fact]
    public void ARequestTheWatcherGaveUpOnIsIgnored()
    {
        _mod.StartGame();
        Announce(requestId: 77, requestUnixMilliseconds: _nowUnixMilliseconds - GIVEN_UP_REQUEST_AGE_MILLISECONDS);

        AdvanceAndAnswerWithLiveSave();

        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(0, ReadReport().LastRequestId);
    }

    [Fact]
    public void ADeadCharacterIsNotSaved()
    {
        _mod.StartGame();
        _mod.IsPlayerDead = true;
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();
        ModReport report = ReadReport();

        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(SaveReply.SkippedDead, report.LastRequestReply);
        Assert.Equal(PlayerState.Dead, report.PlayerState);
    }

    [Fact]
    public void ADeathIsReportedTheMomentItHappens()
    {
        _mod.StartGame();
        _mod.IsPlayerDead = true;

        _mod.RaisePlayerDeath();

        Assert.Equal(PlayerState.Dead, ReadReport().PlayerState);
    }

    [Fact]
    public void ADeathAndTheNextCharacterAreReportedInTheirFirstFrameWithoutAWordOfTheGame()
    {
        _mod.StartGame();
        _mod.IsPlayerDead = true;
        TickFrame();
        ModReport deathReport = ReadReport();
        TickFrame();
        _mod.RaisePlayerDeath();
        ModReport reportAfterTheEvent = ReadReport();
        _mod.IsPlayerDead = false;
        TickFrame();

        Assert.Equal(PlayerState.Dead, deathReport.PlayerState);
        Assert.Equal(deathReport.ReportUnixMilliseconds, reportAfterTheEvent.ReportUnixMilliseconds);
        Assert.Equal(PlayerState.Alive, ReadReport().PlayerState);
    }

    [Fact]
    public void WithoutACharacterTheRequestIsAnsweredWithoutASave()
    {
        _mod.StartGame();
        _mod.HasPlayer = false;
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.Equal(SaveReply.SkippedOther, ReadReport().LastRequestReply);
        Assert.Equal(PlayerState.Unknown, ReadReport().PlayerState);
    }

    [Fact]
    public void AHalfWrittenWatcherFileIsLeftAloneUntilItIsWhole()
    {
        _mod.StartGame();
        Directory.CreateDirectory(_channel.DirectoryPath);
        File.WriteAllText(_channel.AnnouncementFilePath, $"protocol=1\nrequestId=77\nrequestUnixMs={_nowUnixMilliseconds}\n", Encoding.ASCII);

        AdvanceAndAnswerWithLiveSave();

        Assert.Empty(_mod.SavedLiveSaveParts);

        Announce(requestId: 77);
        AdvanceAndAnswerWithLiveSave();

        Assert.Equal(77, ReadReport().LastRequestId);
        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
    }

    [Fact]
    public void TheReportIsRewrittenWhileTheSaveIsLoaded()
    {
        _mod.StartGame();

        AdvanceAndTick(REPORT_STEP_MILLISECONDS);

        Assert.Equal(START_UNIX_MILLISECONDS + REPORT_STEP_MILLISECONDS, ReadReport().ReportUnixMilliseconds);
    }

    [Fact]
    public void AFullSaveTheGameMadeOnItsOwnIsReported()
    {
        _mod.StartGame();
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;

        _mod.RaisePostSave();
        ModReport report = ReadReport();

        Assert.Equal(_nowUnixMilliseconds, report.LastFullSaveUnixMilliseconds);
        Assert.False(report.WasLastFullSaveRequested);
        Assert.Equal(0, _mod.SaveGameCallCount);
    }

    [Fact]
    public void ANoticeIsShownOnceAndFadesAway()
    {
        _mod.StartGame();
        Announce(noticeId: 5, noticeText: NOTICE_TEXT);

        AdvanceAndTick();

        Assert.Equal(NOTICE_TEXT, _mod.Draw());

        _nowUnixMilliseconds += NOTICE_LIFETIME_MILLISECONDS;

        Assert.Null(_mod.Draw());

        // The same notice is still in the watcher's file.
        AdvanceAndTick();

        Assert.Null(_mod.Draw());
    }

    [Fact]
    public void ANoticeFromBeforeTheSaveWasLoadedIsNotShown()
    {
        Announce(noticeId: 5, noticeText: NOTICE_TEXT);
        _mod.StartGame();

        AdvanceAndTick();

        Assert.Null(_mod.Draw());
    }

    [Fact]
    public void RoutineNoticesCanBeTurnedOffButWarningsStay()
    {
        _mod.StartGame();
        Announce(showNotices: false, noticeId: 5, noticeText: NOTICE_TEXT);

        AdvanceAndTick();

        Assert.Null(_mod.Draw());

        Announce(showNotices: false, noticeId: 6, noticeText: WARNING_TEXT, noticeKind: ModNoticeKind.Warning);
        AdvanceAndTick();

        Assert.Equal(WARNING_TEXT, _mod.Draw());
    }

    [Fact]
    public void SpiffoPacksHisBoxOnTheGamesVersionLineWhileABackupIsMade()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();

        List<SpiffoFrame> frames = WatchFrames(SPIFFO_LEAST_PACKING_MILLISECONDS);
        List<TimedPicture> pictures = PicturesOf(frames);
        List<ScreenBounds> visibleBounds = [.. pictures.Select(timedPicture => VisibleBoundsOf(timedPicture.Picture))];
        ScreenPoint feet = FeetOf(pictures[0].Picture);

        Assert.Equal(frames.Count, pictures.Count);
        Assert.All(frames, frame => Assert.Null(frame.Line));
        Assert.All(frames, frame => Assert.Null(frame.TopLine));
        Assert.All(pictures, timedPicture => Assert.Equal(ModScriptHost.SPIFFO_PICTURE_PATH, timedPicture.Picture.PicturePath));

        Assert.InRange(feet.Y, VERSION_LINE_TOP - SAME_PLACE_TOLERANCE, VERSION_LINE_TOP + SAME_PLACE_TOLERANCE);
        Assert.InRange(visibleBounds[0].Right, VERSION_TEXT_END - SIZE_TOLERANCE, VERSION_TEXT_END + SIZE_TOLERANCE);
        Assert.All(visibleBounds, bounds => Assert.InRange(bounds.Right, VERSION_TEXT_END - SPECK_REACH, ModScriptHost.SCREEN_WIDTH));
        Assert.All(visibleBounds, bounds => Assert.InRange(bounds.Bottom - bounds.Top, MOODLE_SIZE_AT_1X * 0.85, MOODLE_SIZE_AT_1X * 1.1));

        Assert.InRange(pictures.Min(timedPicture => timedPicture.Picture.Height) / pictures.Max(timedPicture => timedPicture.Picture.Height), 0.85, 0.95);
        Assert.InRange(pictures.Max(timedPicture => timedPicture.Picture.TurnDegrees), 1.5, 3);
        Assert.InRange(pictures.Min(timedPicture => timedPicture.Picture.TurnDegrees), -1.5, -0.3);
        Assert.All(pictures, timedPicture => AssertSamePlace(feet, FeetOf(timedPicture.Picture)));

        double leastHeight = pictures.Min(timedPicture => timedPicture.Picture.Height);
        List<int> puffStartIndexes = [.. Enumerable.Range(1, frames.Count - 1).Where(index => frames[index].Specks.Count > 0 && frames[index - 1].Specks.Count == 0)];
        Assert.All(frames, frame => Assert.True(frame.Specks.Count is 0 or SPIFFO_SPECKS_PER_PUSH));
        Assert.Equal(SPIFFO_LEAST_PACKING_MILLISECONDS / SPIFFO_PUSH_MILLISECONDS, puffStartIndexes.Count);
        Assert.All(puffStartIndexes, index => Assert.InRange(pictures[index].Picture.Height, leastHeight, leastHeight * 1.02));
        Assert.All(frames.SelectMany(frame => frame.Specks), speck =>
        {
            ScreenPoint middle = MiddleOf(speck);
            Assert.InRange(middle.X, visibleBounds[0].Left - SPECK_REACH, Math.Min(visibleBounds[0].Right + SPECK_REACH, ModScriptHost.SCREEN_WIDTH));
            Assert.InRange(middle.Y, visibleBounds[0].Top, feet.Y);
        });
        Assert.Empty(_mod.ReportedProblems);
    }

    [Theory]
    [InlineData(7, 2, 48)]
    [InlineData(7, 5, 96)]
    [InlineData(7, 1, 32)]
    [InlineData(1, 5, 32)]
    [InlineData(5, 2, 96)]
    [InlineData(6, 2, 128)]
    [InlineData(0, 2, 32)]
    public void SpiffoIsAsTallAsTheGameDrawsAMoodle(int moodleSizeOption, int fontSizeReal, double moodleSize)
    {
        _mod.MoodleSizeOption = moodleSizeOption;
        _mod.FontSizeReal = fontSizeReal;

        ScreenBounds bounds = WatchSpiffoStartPacking();

        Assert.InRange(bounds.Bottom - bounds.Top, moodleSize - SIZE_TOLERANCE, moodleSize + SIZE_TOLERANCE);
        Assert.InRange(bounds.Bottom, VERSION_LINE_TOP - SIZE_TOLERANCE, VERSION_LINE_TOP + SIZE_TOLERANCE);
        Assert.InRange(bounds.Right, VERSION_TEXT_END - SIZE_TOLERANCE, VERSION_TEXT_END + SIZE_TOLERANCE);
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void AGameWhoseMoodleSizeCannotBeReadGetsSpiffoAboutAsTallAsAMoodle()
    {
        _mod.HasMoodleOptions = false;

        ScreenBounds bounds = WatchSpiffoStartPacking();

        // Two and a half lines of the small font, 47.5 dots at 1x where a moodle is 48.
        Assert.InRange(bounds.Bottom - bounds.Top, ModScriptHost.FONT_HEIGHT * 2.5 - SIZE_TOLERANCE, ModScriptHost.FONT_HEIGHT * 2.5 + SIZE_TOLERANCE);
        Assert.InRange(bounds.Right, VERSION_TEXT_END - SIZE_TOLERANCE, VERSION_TEXT_END + SIZE_TOLERANCE);
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void SpiffoEndsHisPushOnceTheBackupIsMadeThenHopsAndFadesAway()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();
        long startedUnixMilliseconds = _nowUnixMilliseconds;

        // The backup is made while he is in his third push.
        List<TimedPicture> packingPictures = PicturesOf(WatchFrames(SPIFFO_PUSH_MILLISECONDS * 2 + SPIFFO_PUSH_MILLISECONDS / 2));
        ScreenPoint feet = FeetOf(packingPictures[^1].Picture);
        Announce(requestId: 77, noticeId: 9, noticeText: NOTICE_TEXT, noticeKind: ModNoticeKind.Backup, watcherVersion: REQUIRED_WATCHER_VERSION);
        List<SpiffoFrame> frames = WatchFrames(
            POLL_STEP_MILLISECONDS + SPIFFO_PUSH_MILLISECONDS + SPIFFO_DONE_MILLISECONDS + SPIFFO_FADE_MILLISECONDS);

        int firstDoneIndex = FindFirstDoneIndex(frames);
        Assert.True(firstDoneIndex > 0);
        long doneUnixMilliseconds = frames[firstDoneIndex].UnixMilliseconds;
        List<SpiffoFrame> doneFrames = [.. frames.Skip(firstDoneIndex)];
        List<TimedPicture> donePictures = PicturesOf(doneFrames);
        List<double> doneAlphas = [.. donePictures.Select(timedPicture => timedPicture.Picture.Alpha)];
        List<double> lifts = [.. donePictures.Select(timedPicture => feet.Y - FeetOf(timedPicture.Picture).Y)];

        Assert.InRange((doneUnixMilliseconds - startedUnixMilliseconds) % SPIFFO_PUSH_MILLISECONDS, 0, FRAME_MILLISECONDS - 1);
        Assert.All(doneFrames, frame => Assert.Empty(frame.Specks));

        Assert.InRange(lifts.Max(), SPIFFO_HOP_HEIGHT - 0.5, SPIFFO_HOP_HEIGHT + SAME_PLACE_TOLERANCE);
        Assert.All(
            donePictures.Where(timedPicture => timedPicture.UnixMilliseconds - doneUnixMilliseconds >= SPIFFO_HOP_MILLISECONDS + SPIFFO_LANDING_MILLISECONDS),
            timedPicture =>
            {
                Assert.Equal(ModScriptHost.SPIFFO_PICTURE_WIDTH / (double)ModScriptHost.SPIFFO_PICTURE_HEIGHT, timedPicture.Picture.Width / timedPicture.Picture.Height, 6);
                AssertSamePlace(feet, FeetOf(timedPicture.Picture));
                Assert.InRange(VisibleBoundsOf(timedPicture.Picture).Right, VERSION_TEXT_END - SIZE_TOLERANCE, VERSION_TEXT_END + SIZE_TOLERANCE);
            });

        Assert.InRange(
            donePictures[^1].UnixMilliseconds - doneUnixMilliseconds,
            SPIFFO_DONE_MILLISECONDS + SPIFFO_FADE_MILLISECONDS - FRAME_MILLISECONDS * 2,
            SPIFFO_DONE_MILLISECONDS + SPIFFO_FADE_MILLISECONDS);
        Assert.Equal(1, doneAlphas[0]);
        Assert.Contains(doneAlphas, alpha => alpha is > 0 and < 1);
        Assert.All(doneAlphas.Zip(doneAlphas.Skip(1)), pair => Assert.True(pair.Second <= pair.First));
        Assert.Null(frames[^1].Picture);
        Assert.All(frames, frame => Assert.Null(frame.Line));
        Assert.All(frames, frame => Assert.Null(frame.TopLine));
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void ABackupMadeWithoutSavingTheGameFirstGetsSpiffoForThreePushes()
    {
        _mod.StartGame();
        Announce(noticeId: 9, noticeText: NOTICE_TEXT, noticeKind: ModNoticeKind.Backup, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();
        long madeUnixMilliseconds = _nowUnixMilliseconds;

        List<SpiffoFrame> frames = WatchFrames(SPIFFO_LEAST_PACKING_MILLISECONDS + SPIFFO_DONE_MILLISECONDS + SPIFFO_FADE_MILLISECONDS + POLL_STEP_MILLISECONDS);
        SpiffoFrame firstDone = frames[FindFirstDoneIndex(frames)];

        Assert.NotNull(frames[0].Picture);
        Assert.InRange(
            firstDone.UnixMilliseconds - madeUnixMilliseconds,
            SPIFFO_LEAST_PACKING_MILLISECONDS,
            SPIFFO_LEAST_PACKING_MILLISECONDS + FRAME_MILLISECONDS - 1);
        Assert.Null(frames[^1].Picture);
        Assert.All(frames, frame => Assert.Null(frame.Line));
        Assert.All(frames, frame => Assert.Null(frame.TopLine));
    }

    [Fact]
    public void AFailedBackupSendsSpiffoAwayAndWarnsAtTheTop()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();
        TickFrames(SPIFFO_FRAMES_TO_SHOW);
        _mod.Draw();

        Assert.Single(_mod.DrawnPictures);

        Announce(requestId: 77, noticeId: 9, noticeText: WARNING_TEXT, noticeKind: ModNoticeKind.Warning, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();

        Assert.Equal(WARNING_TEXT, _mod.Draw());
        Assert.Empty(_mod.DrawnPictures);
        Assert.Empty(_mod.DrawnTexts);
    }

    [Fact]
    public void ADeathSendsSpiffoAwayUntilABackupIsMadeAllTheSame()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndAnswerWithLiveSave();
        _mod.Draw();

        Assert.Single(_mod.DrawnPictures);

        _mod.IsPlayerDead = true;
        TickFrame();
        _mod.Draw();

        Assert.Empty(_mod.DrawnPictures);

        Announce(requestId: 77, noticeId: 9, noticeText: NOTICE_TEXT, noticeKind: ModNoticeKind.Backup, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();
        TickFrames(SPIFFO_FRAMES_TO_SHOW);
        _mod.Draw();

        Assert.Single(_mod.DrawnPictures);
    }

    [Fact]
    public void SpiffoGivesUpWhenNoWordOfTheBackupComes()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndAnswerWithLiveSave();
        _mod.Draw();

        Assert.Single(_mod.DrawnPictures);

        AdvanceAndTick(SPIFFO_GIVE_UP_MILLISECONDS);
        _mod.Draw();

        Assert.Empty(_mod.DrawnPictures);
        Assert.Empty(_mod.DrawnTexts);
    }

    [Fact]
    public void SpiffoStaysAwayWhileTheRoutineLinesAreTurnedOff()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION, showNotices: false);
        AdvanceAndAnswerWithLiveSave();
        Announce(
            requestId: 77,
            noticeId: 9,
            noticeText: NOTICE_TEXT,
            noticeKind: ModNoticeKind.Backup,
            watcherVersion: REQUIRED_WATCHER_VERSION,
            showNotices: false);

        List<SpiffoFrame> frames = WatchFrames(POLL_STEP_MILLISECONDS * 2);

        Assert.Equal(SaveReply.SavedLive, ReadReport().LastRequestReply);
        Assert.All(frames, frame =>
        {
            Assert.Null(frame.Picture);
            Assert.Null(frame.Line);
            Assert.Null(frame.TopLine);
        });
    }

    [Fact]
    public void AGameWithoutThePictureOfSpiffoGetsALineInHisPlace()
    {
        _mod.HasSpiffoPicture = false;
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();

        List<SpiffoFrame> frames = WatchFrames(SPIFFO_PUSH_MILLISECONDS);
        DrawnText? line = frames[^1].Line;

        Assert.All(frames, frame => Assert.Null(frame.Picture));
        Assert.NotNull(line);
        Assert.Equal(BACKING_UP_TEXT, line.Text);
        Assert.Equal(TextAlignment.Right, line.Alignment);
        Assert.Equal(VERSION_TEXT_END, line.Place.X);
        Assert.Equal(VERSION_LINE_TOP - ModScriptHost.FONT_HEIGHT, line.Place.Y);
        Assert.Empty(_mod.ReportedProblems);
    }

    [Fact]
    public void TheModStaysSilentInMultiplayer()
    {
        _mod.IsMultiplayerClient = true;
        _mod.StartGame();
        Announce(requestId: 77);

        AdvanceAndAnswerWithLiveSave();
        AdvanceAndTick(REPORT_STEP_MILLISECONDS);

        Assert.Equal(0, _mod.SaveGameCallCount);
        Assert.Empty(_mod.SavedLiveSaveParts);
        Assert.False(File.Exists(_channel.ReportFilePath));
    }

    private void Announce(
        long requestId = 0,
        long? requestUnixMilliseconds = null,
        long noticeId = 0,
        string noticeText = "",
        ModNoticeKind noticeKind = ModNoticeKind.Info,
        string watcherVersion = "",
        bool showNotices = true,
        long commandId = 0,
        ModCommandState commandState = ModCommandState.None)
    {
        bool wasWritten = _channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            HeartbeatUnixMilliseconds = _nowUnixMilliseconds,
            WatcherVersion = watcherVersion,
            Settings = new BetterSavesOptions { ShowInGameNotices = showNotices },
            RequestId = requestId,
            RequestUnixMilliseconds = requestUnixMilliseconds ?? _nowUnixMilliseconds,
            NoticeId = noticeId,
            NoticeKind = noticeKind,
            NoticeText = noticeText,
            CommandId = commandId,
            CommandState = commandState
        });

        Assert.True(wasWritten);
    }

    private void AskForBackup(long requestId)
    {
        Assert.True(_mod.BackUpNow().WasAsked);
        Announce(requestId: requestId);
        AdvanceAndTick();
    }

    private void AnswerCommand()
    {
        ModCommand? command = _channel.TryReadCommand();

        Assert.NotNull(command);
        Announce(commandId: command.CommandId, commandState: ModCommandState.Done);
        AdvanceAndTick();
    }

    private void StartNewGame()
    {
        File.Delete(Path.Combine(_workspace.SaveDirectoryPath, BackupVerifier.SAVE_PICTURE_ENTRY_NAME));
        _mod.StartGame();
    }

    private void TickUntilTheFirstPicture()
    {
        TickFrame();
        TickFramesFor(FIRST_PICTURE_DELAY_MILLISECONDS);
    }

    private void AdvanceAndTick(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _nowUnixMilliseconds += milliseconds;
        _mod.Tick();
    }

    private static string WrittenVehicle(int vehicleId) =>
        ModScriptHost.WRITTEN_VEHICLE_PREFIX + vehicleId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void Play(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _mod.IsPausedByKey = false;
        _mod.IsPauseMenuOpen = false;
        _mod.IsWorldMapOpen = false;
        AdvanceAndTick(milliseconds);
    }

    private void AdvanceAndAnswerWithLiveSave()
    {
        AdvanceAndTick();
        TickFrames(_mod.LiveSaveFrameCount);
    }

    private void TickFrame()
    {
        _nowUnixMilliseconds += FRAME_MILLISECONDS;
        _mod.Tick();
    }

    private void TickFrames(int frameCount)
    {
        for (int frameNumber = 0; frameNumber < frameCount; frameNumber++)
        {
            TickFrame();
        }
    }

    private void TickFramesFor(int milliseconds) => TickFrames((milliseconds + FRAME_MILLISECONDS - 1) / FRAME_MILLISECONDS);

    private List<SpiffoFrame> WatchFrames(int milliseconds)
    {
        List<SpiffoFrame> frames = [];
        for (int watchedMilliseconds = 0; watchedMilliseconds < milliseconds; watchedMilliseconds += FRAME_MILLISECONDS)
        {
            TickFrame();
            string? topLine = _mod.Draw();
            frames.Add(new SpiffoFrame(
                _nowUnixMilliseconds,
                _mod.DrawnPictures.Count > 0 ? _mod.DrawnPictures[0] : null,
                _mod.DrawnTexts.Count > 0 ? _mod.DrawnTexts[^1] : null,
                [.. _mod.DrawnShapes],
                topLine));
        }

        return frames;
    }

    private ScreenBounds WatchSpiffoStartPacking()
    {
        _mod.StartGame();
        Play();
        Announce(requestId: 77, watcherVersion: REQUIRED_WATCHER_VERSION);
        AdvanceAndTick();
        TickFrame();
        _mod.Draw();

        Assert.Single(_mod.DrawnPictures);
        return VisibleBoundsOf(_mod.DrawnPictures[0]);
    }

    private static int FindFirstDoneIndex(List<SpiffoFrame> frames) =>
        frames.FindLastIndex(frame => frame.Picture is DrawnPicture picture && Math.Abs(picture.TurnDegrees) > UPRIGHT_TOLERANCE_DEGREES) + 1;

    private static List<TimedPicture> PicturesOf(IEnumerable<SpiffoFrame> frames)
    {
        List<TimedPicture> pictures = [];
        foreach (SpiffoFrame frame in frames)
        {
            if (frame.Picture is DrawnPicture picture)
            {
                pictures.Add(new TimedPicture(frame.UnixMilliseconds, picture));
            }
        }

        return pictures;
    }

    private static ScreenPoint FeetOf(DrawnPicture picture) => picture.PointAt(
        (ModScriptHost.SPIFFO_VISIBLE_LEFT + ModScriptHost.SPIFFO_VISIBLE_RIGHT) / 2.0 / ModScriptHost.SPIFFO_PICTURE_WIDTH,
        (double)ModScriptHost.SPIFFO_VISIBLE_BOTTOM / ModScriptHost.SPIFFO_PICTURE_HEIGHT);

    private static ScreenBounds VisibleBoundsOf(DrawnPicture picture)
    {
        double leftShare = (double)ModScriptHost.SPIFFO_VISIBLE_LEFT / ModScriptHost.SPIFFO_PICTURE_WIDTH;
        double topShare = (double)ModScriptHost.SPIFFO_VISIBLE_TOP / ModScriptHost.SPIFFO_PICTURE_HEIGHT;
        double rightShare = (double)ModScriptHost.SPIFFO_VISIBLE_RIGHT / ModScriptHost.SPIFFO_PICTURE_WIDTH;
        double bottomShare = (double)ModScriptHost.SPIFFO_VISIBLE_BOTTOM / ModScriptHost.SPIFFO_PICTURE_HEIGHT;
        ScreenPoint[] corners =
        [
            picture.PointAt(leftShare, topShare),
            picture.PointAt(rightShare, topShare),
            picture.PointAt(rightShare, bottomShare),
            picture.PointAt(leftShare, bottomShare),
        ];

        return new ScreenBounds(
            corners.Min(corner => corner.X),
            corners.Min(corner => corner.Y),
            corners.Max(corner => corner.X),
            corners.Max(corner => corner.Y));
    }

    private static ScreenPoint MiddleOf(DrawnShape shape) => new(
        (shape.First.X + shape.Second.X + shape.Third.X + shape.Fourth.X) / 4,
        (shape.First.Y + shape.Second.Y + shape.Third.Y + shape.Fourth.Y) / 4);

    private static void AssertSamePlace(ScreenPoint expected, ScreenPoint actual)
    {
        Assert.InRange(actual.X, expected.X - SAME_PLACE_TOLERANCE, expected.X + SAME_PLACE_TOLERANCE);
        Assert.InRange(actual.Y, expected.Y - SAME_PLACE_TOLERANCE, expected.Y + SAME_PLACE_TOLERANCE);
    }

    private void SlowDownPart(string slowPartName, int milliseconds) =>
        _mod.OnLiveSavePart = partName =>
        {
            if (partName == slowPartName)
            {
                _nowUnixMilliseconds += milliseconds;
            }
        };

    private ModReport ReadReport()
    {
        ModReport? report = _channel.TryReadReport();

        Assert.NotNull(report);
        return report;
    }

    private sealed record SpiffoFrame(long UnixMilliseconds, DrawnPicture? Picture, DrawnText? Line, IReadOnlyList<DrawnShape> Specks, string? TopLine);

    private sealed record TimedPicture(long UnixMilliseconds, DrawnPicture Picture);

    private readonly record struct ScreenBounds(double Left, double Top, double Right, double Bottom);
}
