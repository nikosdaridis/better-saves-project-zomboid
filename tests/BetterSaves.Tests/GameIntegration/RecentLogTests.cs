using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Tests.Watching;

namespace BetterSaves.Tests.GameIntegration;

public sealed class RecentLogTests : IDisposable
{
    private const int KEPT_LINE_COUNT = 5;
    private const int MAXIMUM_LINE_LENGTH = 300;
    private const string USER_DIRECTORY_PATH = @"C:\Users\Jane.Doe";
    private const string USER_NAME = "JaneD";
    private const string LOCAL_TIME_TEXT = "2027-01-10 14:12:03";

    private readonly TestWorkspace _workspace = new();
    private readonly RecordingLog _wholeLog = new();
    private readonly ModChannel _channel;
    private readonly RecentLog _log;

    public RecentLogTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath, _workspace.Paths.ModStorageChannelDirectoryPath);
        _log = OpenLog();
    }

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void TheGameGetsTheNewestLinesAndTheNewestProblemsWithTheOldestFirst()
    {
        MakeGameFolder();
        _log.UseChannel(_channel);

        for (int problemNumber = 1; problemNumber <= KEPT_LINE_COUNT + 1; problemNumber++)
        {
            _log.Warning($"Problem {problemNumber}.");
        }

        for (int lineNumber = 1; lineNumber <= KEPT_LINE_COUNT - 1; lineNumber++)
        {
            _log.Info($"Line {lineNumber}.");
        }

        RecentLines recentLines = ReadRecentLines();

        Assert.Equal([.. Enumerable.Range(2, KEPT_LINE_COUNT).Select(problemNumber => $"{LOCAL_TIME_TEXT} WARN  Problem {problemNumber}.")], recentLines.Problems);
        Assert.Equal(
            [$"{LOCAL_TIME_TEXT} WARN  Problem 6.", .. Enumerable.Range(1, KEPT_LINE_COUNT - 1).Select(lineNumber => $"{LOCAL_TIME_TEXT} INFO  Line {lineNumber}.")],
            recentLines.Lines);
    }

    [Theory]
    [InlineData(@"Home C:\Users\Jane.Doe\BetterSaves, saves c:\users\jane.doe\Zomboid\Saves.", @"Home %USERPROFILE%\BetterSaves, saves %USERPROFILE%\Zomboid\Saves.")]
    [InlineData(@"Could not listen to D:\Games\janed\Zomboid", @"Could not listen to D:\Games\%USERNAME%\Zomboid")]
    [InlineData("JaneD and Jane.Doe and JANED", "%USERNAME% and %USERNAME% and %USERNAME%")]
    [InlineData("Backup of Sandbox/JaneD_World", "Backup of Sandbox/%USERNAME%_World")]
    [InlineData("Backup of Sandbox/Janedale: 3 files", "Backup of Sandbox/Janedale: 3 files")]
    public void NothingInTheLinesNamesThePlayer(string message, string expectedMessage)
    {
        MakeGameFolder();
        _log.UseChannel(_channel);

        _log.Info(message);

        Assert.Equal([$"{LOCAL_TIME_TEXT} INFO  {expectedMessage}"], ReadRecentLines().Lines);
        Assert.Contains(message, _wholeLog.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAccountWithoutAFolderOfItsOwnChangesNothingInTheLines()
    {
        MakeGameFolder();
        RecentLog log = new(NullLog.Instance, new StoppedClock(), userDirectoryPath: string.Empty, userName: string.Empty);
        log.UseChannel(_channel);

        log.Info("Watcher started.");

        Assert.Equal([$"{LOCAL_TIME_TEXT} INFO  Watcher started."], ReadRecentLines().Lines);
    }

    [Fact]
    public void AnErrorSaysWhatItWasInOneLine()
    {
        MakeGameFolder();
        _log.UseChannel(_channel);

        _log.Error("The backup failed.", new IOException($"There is not enough space.{Environment.NewLine}'{USER_DIRECTORY_PATH}'"));

        Assert.Equal([$"{LOCAL_TIME_TEXT} ERROR The backup failed. IOException: There is not enough space.??'%USERPROFILE%'"], ReadRecentLines().Problems);
    }

    [Fact]
    public void ALineThatIsTooLongIsCut()
    {
        MakeGameFolder();
        _log.UseChannel(_channel);
        string start = $"{LOCAL_TIME_TEXT} INFO  ";

        _log.Info(new string('x', MAXIMUM_LINE_LENGTH - start.Length));
        _log.Info(new string('y', MAXIMUM_LINE_LENGTH - start.Length + 1));
        IReadOnlyList<string> lines = ReadRecentLines().Lines;

        Assert.All(lines, static line => Assert.Equal(MAXIMUM_LINE_LENGTH, line.Length));
        Assert.EndsWith("xxxx", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("y...", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ARestartKeepsWhatTheRunBeforeHadToSay()
    {
        MakeGameFolder();
        _log.UseChannel(_channel);
        _log.Error("The watcher ended because of an error.");

        RecentLog nextLog = OpenLog();
        nextLog.Warning("The settings file could not be read.");
        nextLog.UseChannel(_channel);
        nextLog.Info("Watcher started.");

        RecentLines recentLines = ReadRecentLines();
        string earlierError = $"{LOCAL_TIME_TEXT} ERROR The watcher ended because of an error.";
        string laterWarning = $"{LOCAL_TIME_TEXT} WARN  The settings file could not be read.";

        Assert.Equal([earlierError, laterWarning], recentLines.Problems);
        Assert.Equal([earlierError, laterWarning, $"{LOCAL_TIME_TEXT} INFO  Watcher started."], recentLines.Lines);
    }

    [Fact]
    public void AnotherFolderOfTheGameGetsTheLinesOfThisRunAndNotItsOwnOldOnes()
    {
        MakeGameFolder();
        _log.UseChannel(_channel);
        _log.Info("In the first folder.");
        ModChannel otherChannel = new(Path.Combine(_workspace.RootPath, "OtherLua", "BetterSaves"));
        Directory.CreateDirectory(otherChannel.DirectoryPath);
        Assert.True(otherChannel.TryWriteRecentLines(new RecentLines(["An old problem."], ["An old line."])));

        _log.UseChannel(otherChannel);

        RecentLines? recentLines = otherChannel.TryReadRecentLines();
        Assert.NotNull(recentLines);
        Assert.Empty(recentLines.Problems);
        Assert.Equal([$"{LOCAL_TIME_TEXT} INFO  In the first folder."], recentLines.Lines);
    }

    [Fact]
    public void UntilTheGameHasMadeItsFolderTheLinesWait()
    {
        _log.UseChannel(_channel);
        _log.Info("Watcher started.");

        Assert.False(Directory.Exists(_channel.DirectoryPath));

        MakeGameFolder();
        _log.UseChannel(_channel);

        Assert.Equal([$"{LOCAL_TIME_TEXT} INFO  Watcher started."], ReadRecentLines().Lines);
    }

    private RecentLog OpenLog() => new(_wholeLog, new StoppedClock(), USER_DIRECTORY_PATH, USER_NAME);

    private void MakeGameFolder() => Directory.CreateDirectory(_channel.DirectoryPath);

    private RecentLines ReadRecentLines() => _channel.TryReadRecentLines() ?? throw new InvalidDataException("The game got no lines.");

    private sealed class StoppedClock : TimeProvider
    {
        private static readonly TimeSpan LOCAL_OFFSET = TimeSpan.FromHours(2);

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("Test", LOCAL_OFFSET, "Test", "Test");

        public override DateTimeOffset GetUtcNow() => new(2027, 1, 10, 12, 12, 3, TimeSpan.Zero);
    }
}
