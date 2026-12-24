using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;

namespace BetterSaves.Watching;

/// <summary>
/// The timer may only repeat what the watcher's own thread built, or the mod could read a mix of old and new state.
/// </summary>
internal sealed class AnnouncementWriter : IDisposable
{
    private readonly Lock _writeLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly IBetterSavesLog _log;
    private readonly TimeSpan _busyDelay;
    private readonly TimeSpan _busyInterval;
    private readonly ITimer _busyTimer;
    private ModChannel? _lastChannel;
    private WatcherAnnouncement? _lastAnnouncement;
    private int? _commandProgressPercent;
    private bool _isLookRunning;
    private bool _isBusy;
    private bool _isDisposed;
    private bool _hasReportedRenewalFailure;

    public AnnouncementWriter(WatcherTimings timings, TimeProvider timeProvider, IBetterSavesLog log)
    {
        _timeProvider = timeProvider;
        _log = log;
        _busyDelay = timings.BusyHeartbeatDelay;
        _busyInterval = timings.BusyHeartbeatInterval;
        _busyTimer = timeProvider.CreateTimer(_ => RenewWhileBusy(), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public bool TryWrite(ModChannel channel, WatcherAnnouncement announcement)
    {
        lock (_writeLock)
        {
            WatcherAnnouncement markedAnnouncement = announcement with { IsBusy = _isBusy, CommandProgressPercent = _commandProgressPercent };

            // Kept even when the file is busy right now, so that the next renewal delivers it.
            _lastChannel = channel;
            _lastAnnouncement = markedAnnouncement;

            return channel.TryWriteAnnouncement(markedAnnouncement);
        }
    }

    /// <summary>
    /// Every announcement carries the percent until <see langword="null"/> takes it off.
    /// </summary>
    public void SetCommandProgress(int? percent)
    {
        lock (_writeLock)
        {
            _commandProgressPercent = percent;
        }
    }

    public void BeginLook()
    {
        lock (_writeLock)
        {
            _isLookRunning = true;
            _isBusy = false;
        }

        _busyTimer.Change(_busyDelay, _busyInterval);
    }

    /// <summary>
    /// True means that the file still carries the busy mark, so the caller must write the announcement again.
    /// </summary>
    public bool EndLook()
    {
        _busyTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        lock (_writeLock)
        {
            bool wasBusy = _isBusy;
            _isLookRunning = false;
            _isBusy = false;
            return wasBusy;
        }
    }

    public void Dispose()
    {
        // A renewal that is writing finishes first, and later ones find nothing to do.
        lock (_writeLock)
        {
            _isDisposed = true;
            _isLookRunning = false;
        }

        _busyTimer.Dispose();
    }

    private void RenewWhileBusy()
    {
        try
        {
            lock (_writeLock)
            {
                if (_isDisposed || !_isLookRunning || _lastChannel is not ModChannel channel || _lastAnnouncement is not WatcherAnnouncement lastAnnouncement)
                {
                    return;
                }

                _isBusy = true;
                _lastAnnouncement = lastAnnouncement with
                {
                    HeartbeatUnixMilliseconds = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds(),
                    IsBusy = true,
                    CommandProgressPercent = _commandProgressPercent
                };
                channel.TryWriteAnnouncement(_lastAnnouncement);
            }
        }
        catch (Exception exception)
        {
            // An error on the timer's thread would end the whole program.
            if (!_hasReportedRenewalFailure)
            {
                _hasReportedRenewalFailure = true;
                _log.Error("The heartbeat for the mod could not be renewed while the watcher was busy.", exception);
            }
        }
    }
}
