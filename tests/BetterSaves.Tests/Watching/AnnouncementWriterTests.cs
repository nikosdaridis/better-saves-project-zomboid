using System.Text;
using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Watching;

namespace BetterSaves.Tests.Watching;

public sealed class AnnouncementWriterTests : IDisposable
{
    private const long FIRST_HEARTBEAT_UNIX_MILLISECONDS = 1_000;
    private const long COMMAND_ID = 1_795_000_000_123;
    private const int PROGRESS_PERCENT = 42;

    private static readonly TimeSpan NO_RENEWAL_OBSERVATION_TIME = TimeSpan.FromMilliseconds(300);

    private static readonly WatcherTimings QUICK_TIMINGS = new()
    {
        BusyHeartbeatDelay = TimeSpan.FromMilliseconds(20),
        BusyHeartbeatInterval = TimeSpan.FromMilliseconds(20)
    };

    private static readonly WatcherTimings SLOW_TIMINGS = new()
    {
        BusyHeartbeatDelay = TimeSpan.FromSeconds(30),
        BusyHeartbeatInterval = TimeSpan.FromSeconds(30)
    };

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly RecordingLog _log = new();

    public AnnouncementWriterTests() => _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void ALookThatRunsLongRenewsTheHeartbeatWithTheBusyMarkAndThePercent()
    {
        using AnnouncementWriter writer = new(QUICK_TIMINGS, TimeProvider.System, _log);
        writer.BeginLook();
        Assert.True(writer.TryWrite(_channel, NewAnnouncement()));
        writer.SetCommandProgress(PROGRESS_PERCENT);

        Dictionary<string, string> renewedValueMap = Waiting.For(
            () => TryReadAnnouncement() is { } valueMap && IsBusy(valueMap) && ReadProgress(valueMap) == ModProtocol.ToText(PROGRESS_PERCENT) ? valueMap : null,
            "The writer never renewed the announcement with the busy mark and the percent.");

        Assert.True(ModProtocol.ReadLong(renewedValueMap, ModProtocol.HEARTBEAT_KEY) > FIRST_HEARTBEAT_UNIX_MILLISECONDS);
        Assert.Equal(ModProtocol.ToText(COMMAND_ID), renewedValueMap[ModProtocol.COMMAND_ID_KEY]);

        Assert.True(writer.EndLook());
        writer.SetCommandProgress(null);
        Assert.True(writer.TryWrite(_channel, NewAnnouncement()));
        Dictionary<string, string> finalValueMap = Waiting.For(TryReadAnnouncement, "The last announcement could not be read whole.");

        Assert.False(IsBusy(finalValueMap));
        Assert.Equal(string.Empty, ReadProgress(finalValueMap));
    }

    [Fact]
    public void ALookThatEndsInTimeLeavesNoBusyMark()
    {
        using AnnouncementWriter writer = new(SLOW_TIMINGS, TimeProvider.System, _log);
        writer.BeginLook();
        Assert.True(writer.TryWrite(_channel, NewAnnouncement()));

        Assert.False(writer.EndLook());
        Assert.False(IsBusy(Waiting.For(TryReadAnnouncement, "The announcement could not be read whole.")));
    }

    [Fact]
    public void NothingIsRenewedOnceTheLookIsOverOrTheWriterIsGone()
    {
        AnnouncementWriter writer = new(QUICK_TIMINGS, TimeProvider.System, _log);
        writer.BeginLook();
        writer.TryWrite(_channel, NewAnnouncement());
        Waiting.Until(() => TryReadAnnouncement() is { } valueMap && IsBusy(valueMap), "The writer never renewed the announcement.");

        writer.EndLook();
        File.Delete(_channel.AnnouncementFilePath);
        Thread.Sleep(NO_RENEWAL_OBSERVATION_TIME);

        Assert.False(File.Exists(_channel.AnnouncementFilePath), "The announcement was renewed after the look had ended.");

        writer.BeginLook();
        writer.Dispose();
        File.Delete(_channel.AnnouncementFilePath);
        Thread.Sleep(NO_RENEWAL_OBSERVATION_TIME);

        Assert.False(File.Exists(_channel.AnnouncementFilePath), "The announcement was renewed after the writer was disposed.");
        Assert.Equal(string.Empty, _log.ToString());
    }

    private static WatcherAnnouncement NewAnnouncement() => new()
    {
        HeartbeatUnixMilliseconds = FIRST_HEARTBEAT_UNIX_MILLISECONDS,
        Settings = new BetterSavesOptions(),
        CommandId = COMMAND_ID,
        CommandState = ModCommandState.Working
    };

    private static bool IsBusy(Dictionary<string, string> valueMap) =>
        valueMap.GetValueOrDefault(ModProtocol.BUSY_KEY) == ModProtocol.TRUE_VALUE;

    private static string? ReadProgress(Dictionary<string, string> valueMap) =>
        valueMap.GetValueOrDefault(ModProtocol.COMMAND_PROGRESS_KEY);

    /// <summary>
    /// Null while the announcement is missing or being written.
    /// </summary>
    private Dictionary<string, string>? TryReadAnnouncement()
    {
        try
        {
            using FileStream announcementFile = new(_channel.AnnouncementFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader announcementReader = new(announcementFile, Encoding.UTF8);

            return ModProtocol.TryParse(announcementReader.ReadToEnd(), out Dictionary<string, string> valueMap) ? valueMap : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
