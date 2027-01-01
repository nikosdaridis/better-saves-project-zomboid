using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModReportTests : IDisposable
{
    private const string LUA_DIRECTORY_NAME = "Lua";
    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";
    private const string TOO_OLD_WATCHER_VERSION = "0.0.9";
    private const string SAVE_KEY = $"{TestWorkspace.GAME_MODE}/{TestWorkspace.SAVE_NAME}";
    private const string PROBLEM_LINE = $"2027-01-10 14:12:03 ERROR The backup of {SAVE_KEY} failed (attempt 1 in a row).";
    private const string LOG_LINE = $"2027-01-10 14:13:12 INFO  Backup of {SAVE_KEY}: 2 files.";
    private const string MOD_ERRORS_TITLE = "Errors of the mod";
    private const string FAILING_TASK = "drawing the window";

    // The numbers of LIMIT in BetterSavesReport.lua.
    private const int MAXIMUM_REPORT_LENGTH = 3_000;
    private const int MAXIMUM_MOD_ERROR_LENGTH = 200;
    private const int MAXIMUM_MOD_ERROR_COUNT = 3;

    // The number of lines and their length in RecentLog.cs.
    private const int KEPT_LINE_COUNT = 5;
    private const int MAXIMUM_LINE_LENGTH = 300;

    private static readonly TimeSpan LOCAL_TIME_OFFSET = TimeSpan.FromHours(2);
    private static readonly TimeSpan POLL_STEP = TimeSpan.FromMilliseconds(600);

    // A little longer than BetterSavesClient.lua takes a heartbeat for a sign of life.
    private static readonly TimeSpan HEARTBEAT_LIFETIME = TimeSpan.FromSeconds(91);

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly ModScriptHost _mod;
    private DateTimeOffset _now = new(2027, 1, 10, 14, 15, 0, LOCAL_TIME_OFFSET);

    public ModReportTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        // A report is in English whatever the player's language is.
        _mod = new ModScriptHost(
            Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME),
            () => _now.ToUnixTimeMilliseconds(),
            hasUserInterface: true,
            translation: GameTranslation.CreateMarked())
        {
            LocalTimeOffset = LOCAL_TIME_OFFSET
        };
    }

    private string ModVersion => _mod.Evaluate("return BetterSaves.VERSION").String;

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void TheReportOfALoadedSaveSaysWhatIsNeededToFindAFault()
    {
        LoadSaveWithBackups();
        WriteLog([PROBLEM_LINE], [PROBLEM_LINE, LOG_LINE]);

        AssertReport(
            $"""
            Better Saves report, 2027-01-10 14:15
            Game {ModScriptHost.GAME_VERSION}, mod {ModVersion}, helper {REQUIRED_WATCHER_VERSION} (running)
            Save {SAVE_KEY}, mod on
            Settings: a backup every 1 min, the newest 50, one a day for 7 days
            Last backup: 2027-01-10 14:13, live save, 71.5 MB

            Last warnings and errors
            {PROBLEM_LINE}

            Last lines of the log
            {PROBLEM_LINE}
            {LOG_LINE}
            """,
            SAVE_KEY);
    }

    [Fact]
    public void WithoutTheHelperTheReportSaysWhatIsMissing()
    {
        EnterMainMenu();

        AssertReport(
            $"""
            Better Saves report, 2027-01-10 14:15
            Game {ModScriptHost.GAME_VERSION}, mod {ModVersion}, helper (missing)
            No save
            Settings: unknown
            Last backup: none

            The helper's log could not be read.
            """,
            saveKey: null);
    }

    [Fact]
    public void AHelperThatHasStoppedLeavesItsLastLinesInTheReport()
    {
        LoadSaveWithBackups();
        WriteLog([PROBLEM_LINE], [LOG_LINE]);

        // Step by step, since a jump of the clock looks like a computer that slept.
        for (TimeSpan silentFor = TimeSpan.Zero; silentFor < HEARTBEAT_LIFETIME; silentFor += POLL_STEP)
        {
            _now += POLL_STEP;
            _mod.Tick();
        }

        string report = ReadReport(SAVE_KEY);

        Assert.Contains($"helper {REQUIRED_WATCHER_VERSION} (stopped)\n", report, StringComparison.Ordinal);
        Assert.EndsWith($"\nLast warnings and errors\n{PROBLEM_LINE}\n\nLast lines of the log\n{LOG_LINE}", report, StringComparison.Ordinal);
    }

    [Fact]
    public void AHelperThatIsTooOldOrNotSeenYetIsCalledSo()
    {
        Assert.Contains(", helper (not seen yet)\n", ReadReport(SAVE_KEY), StringComparison.Ordinal);

        Announce(watcherVersion: TOO_OLD_WATCHER_VERSION);
        EnterMainMenu();

        Assert.Contains($", helper {TOO_OLD_WATCHER_VERSION} (too old)\n", ReadReport(SAVE_KEY), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("hasModList = true, isModActive = true", "mod on")]
    [InlineData("hasModList = true, isModActive = false", "mod off")]
    [InlineData("hasModList = false, isModActive = false", "no list of mods")]
    public void InTheMainMenuTheReportSaysWhetherTheSaveLoadsTheMod(string modState, string expectedText)
    {
        _mod.Evaluate($$"""TestUi.saves = { { folder = [[Sandbox\Riverside]], gameMode = "Sandbox", {{modState}} } }""");
        EnterMainMenu();

        Assert.Contains($"\nSave Sandbox/Riverside, {expectedText}\n", ReadReport("Sandbox/Riverside"), StringComparison.Ordinal);
        Assert.Contains("\nSave Sandbox/Louisville, no longer there\n", ReadReport("Sandbox/Louisville"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(90, 1, 0, false, "a backup every 1 min 30 s, the newest 1, none a day, backups of deleted games kept")]
    [InlineData(600, 5, 1, true, "a backup every 10 min, the newest 5, one a day for 1 day")]
    public void TheReportSaysHowTheHelperIsSet(int intervalSeconds, int newestCount, int dayCount, bool deletesBackupsOfDeletedGames, string expectedText)
    {
        Announce(settings: new BetterSavesOptions
        {
            BackupIntervalSeconds = intervalSeconds,
            MaxBackupCount = newestCount,
            DailyBackupCount = dayCount,
            DeleteBackupsOfDeletedGames = deletesBackupsOfDeletedGames
        });

        Assert.Contains($"\nSettings: {expectedText}\n", ReadReport(SAVE_KEY), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, true, "")]
    [InlineData(true, true, "")]
    [InlineData(false, true, ", not started with Windows")]
    [InlineData(true, false, ", not updated by itself")]
    [InlineData(false, false, ", not started with Windows, not updated by itself")]
    public void TheReportSaysWhatOfTheHelperIsSwitchedOff(bool? startsWithWindows, bool updatesAutomatically, string expectedEnd)
    {
        Announce(settings: new BetterSavesOptions { UpdateAutomatically = updatesAutomatically }, startsWithWindows: startsWithWindows);

        Assert.Contains($", one a day for 7 days{expectedEnd}\n", ReadReport(SAVE_KEY), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\Users\Jane Doe\Zomboid\Lua\x.txt is locked", @"C:\Users\...\Zomboid\Lua\x.txt is locked")]
    [InlineData("no folder c:/USERS/Jane Doe/Zomboid", "no folder c:/USERS/.../Zomboid")]
    [InlineData("two\nlines", "two lines")]
    public void TheErrorsOfTheModAreInTheReportWithoutTheNameOfThePlayer(string problem, string expectedText)
    {
        EnterMainMenu();

        FailInMod(FAILING_TASK, problem);
        string report = ReadReport(SAVE_KEY);

        Assert.Contains($"\n\n{MOD_ERRORS_TITLE}\n{FAILING_TASK} failed: ", report, StringComparison.Ordinal);
        Assert.Contains($"{expectedText}\n\n", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Jane", report, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLongestReportKeepsTheNewestLinesAndStaysShortEnoughForAPost()
    {
        string[] problems = [.. Enumerable.Range(1, KEPT_LINE_COUNT).Select(static number => $"Problem {number} ".PadRight(MAXIMUM_LINE_LENGTH, 'x'))];
        string[] lines = [.. Enumerable.Range(1, KEPT_LINE_COUNT).Select(static number => $"Line {number} ".PadRight(MAXIMUM_LINE_LENGTH, 'y'))];
        LoadSaveWithBackups();
        WriteLog(problems, lines);
        for (int number = 0; number <= MAXIMUM_MOD_ERROR_COUNT; number++)
        {
            FailInMod($"task {number}", new string('z', MAXIMUM_MOD_ERROR_LENGTH));
        }

        string report = ReadReport(SAVE_KEY);
        string[] reportLines = report.Split('\n');

        Assert.InRange(report.Length, MAXIMUM_REPORT_LENGTH - MAXIMUM_LINE_LENGTH, MAXIMUM_REPORT_LENGTH);
        Assert.All(problems, problem => Assert.Contains(problem, reportLines));
        Assert.Equal(lines[^1], reportLines[^1]);
        Assert.DoesNotContain(lines[0], reportLines);

        List<string> modErrors = [.. reportLines.Where(static line => line.StartsWith("task ", StringComparison.Ordinal))];
        Assert.Equal(["task 1", "task 2", "task 3"], modErrors.Select(static line => line[..line.IndexOf(" failed", StringComparison.Ordinal)]));
        Assert.All(modErrors, static line => Assert.Equal(MAXIMUM_MOD_ERROR_LENGTH, line.Length));
    }

    [Fact]
    public void AGameThatHasChangedCostsAWordAndNotTheReport()
    {
        Announce();
        EnterMainMenu();
        _mod.Evaluate("SimpleDateFormat = nil getSaveInfo = nil getCore = function() return {} end");

        Assert.StartsWith(
            $"Better Saves report, time unknown\nGame unknown, mod {ModVersion}, helper {REQUIRED_WATCHER_VERSION} (running)\nSave {SAVE_KEY}, mod unknown\n",
            ReadReport(SAVE_KEY),
            StringComparison.Ordinal);
    }

    private void LoadSaveWithBackups()
    {
        TimeZoneInfo localTimeZone = TimeZoneInfo.CreateCustomTimeZone("Test", LOCAL_TIME_OFFSET, "Test", "Test");
        BackupListing[] backups = [ListBackup(minutesAgo: 2, SaveCompleteness.Live, sizeBytes: 74_973_184), ListBackup(minutesAgo: 9, SaveCompleteness.FullSave, sizeBytes: 1_000)];

        _mod.StartGame();
        Assert.True(_channel.TryWriteBackupList(revision: 1, backups, localTimeZone));
        Announce(backupListRevision: 1);
        _now += POLL_STEP;
        _mod.Tick();
    }

    private BackupListing ListBackup(int minutesAgo, SaveCompleteness completeness, long sizeBytes)
    {
        DateTimeOffset createdUtc = _now.AddMinutes(-minutesAgo).ToUniversalTime();

        return new BackupListing
        {
            Backup = new BackupDescriptor
            {
                FilePath = Path.Combine(_workspace.RootPath, $"{minutesAgo}.zip"),
                Identity = _workspace.Identity,
                CreatedLocal = createdUtc.UtcDateTime,
                Kind = BackupKind.Scheduled,
                Completeness = completeness,
                SizeBytes = sizeBytes
            },
            CreatedUtc = createdUtc
        };
    }

    private void EnterMainMenu()
    {
        _mod.EnterMainMenu();
        _now += POLL_STEP;
        _mod.FrontEndTick();
    }

    private void WriteLog(string[] problems, string[] lines) => Assert.True(_channel.TryWriteRecentLines(new RecentLines(problems, lines)));

    private void Announce(
        long backupListRevision = 0,
        string watcherVersion = REQUIRED_WATCHER_VERSION,
        BetterSavesOptions? settings = null,
        bool? startsWithWindows = null) =>
        Assert.True(_channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = watcherVersion,
            HeartbeatUnixMilliseconds = _now.ToUnixTimeMilliseconds(),
            Settings = settings ?? new BetterSavesOptions(),
            StartsWithWindows = startsWithWindows,
            BackupListRevision = backupListRevision
        }));

    private void FailInMod(string taskName, string problem) => _mod.Evaluate($"BetterSaves.runGuarded('{taskName}', function() error([[{problem}]], 0) end)");

    private string ReadReport(string? saveKey) => _mod.Evaluate($"return BetterSaves.composeProblemReport({(saveKey is null ? "nil" : $"'{saveKey}'")})").String;

    private void AssertReport(string expectedReport, string? saveKey) => Assert.Equal(expectedReport.ReplaceLineEndings("\n"), ReadReport(saveKey));
}
