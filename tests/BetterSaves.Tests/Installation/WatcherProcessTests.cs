using BetterSaves.Infrastructure;
using BetterSaves.Installation;
using BetterSaves.Watching;

namespace BetterSaves.Tests.Installation;

public sealed class WatcherProcessTests : IDisposable
{
    private static readonly TimeSpan LONG_WAIT = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SHORT_WAIT = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan LOOK_INTERVAL = TimeSpan.FromMilliseconds(20);

    private readonly TestWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void WithoutAWatcherThereIsNothingToStopAndNoRequestStays()
    {
        Assert.Equal(SwitchResult.AlreadySo, WatcherProcess.StopAndWait(_workspace.Paths, LONG_WAIT));

        Assert.False(WatcherCommands.IsStopRequested(_workspace.Paths.CommandDirectoryPath));
    }

    [Fact]
    public void AWatcherThatTakesTheStopIsStopped()
    {
        using StandInWatcher watcher = new(_workspace, takesStop: true);

        Assert.Equal(SwitchResult.Done, WatcherProcess.StopAndWait(_workspace.Paths, LONG_WAIT));

        Assert.False(WatcherCommands.IsStopRequested(_workspace.Paths.CommandDirectoryPath));
    }

    [Fact]
    public void AWatcherThatIsTooBusyToLookKeepsTheRequestUntilAStartTakesItBack()
    {
        using StandInWatcher watcher = new(_workspace, takesStop: false);

        Assert.Equal(SwitchResult.Failed, WatcherProcess.StopAndWait(_workspace.Paths, SHORT_WAIT));

        Assert.True(WatcherCommands.IsStopRequested(_workspace.Paths.CommandDirectoryPath));
        Assert.True(WatcherCommands.TryTakeStop(_workspace.Paths.CommandDirectoryPath));
        Assert.False(WatcherCommands.IsStopRequested(_workspace.Paths.CommandDirectoryPath));
    }

    [Fact]
    public void WhetherAWatcherRunsIsKnownWithoutWaitingForNothing()
    {
        string homeDirectoryPath = _workspace.Paths.HomeDirectoryPath;

        Assert.True(WatcherProcess.WaitUntilEnded(homeDirectoryPath, TimeSpan.Zero));
        Assert.False(WatcherProcess.WaitUntilRunning(homeDirectoryPath, TimeSpan.Zero));

        using StandInWatcher watcher = new(_workspace, takesStop: false);

        Assert.True(WatcherProcess.WaitUntilRunning(homeDirectoryPath, TimeSpan.Zero));
        Assert.False(WatcherProcess.WaitUntilEnded(homeDirectoryPath, SHORT_WAIT));
    }

    /// <summary>
    /// Holds the lock of a running watcher on a thread of its own, as only the thread that took it can release it.
    /// </summary>
    private sealed class StandInWatcher : IDisposable
    {
        private readonly ManualResetEventSlim _isRunning = new();
        private readonly CancellationTokenSource _end = new();
        private readonly Thread _thread;

        public StandInWatcher(TestWorkspace workspace, bool takesStop)
        {
            _thread = new Thread(() =>
            {
                using CrossProcessLock singleInstanceLock = CrossProcessLock.Acquire(WatcherService.SINGLE_INSTANCE_LOCK_PURPOSE, workspace.Paths.HomeDirectoryPath, LONG_WAIT);
                _isRunning.Set();

                while (!_end.IsCancellationRequested && !(takesStop && WatcherCommands.TryTakeStop(workspace.Paths.CommandDirectoryPath)))
                {
                    Thread.Sleep(LOOK_INTERVAL);
                }
            });
            _thread.Start();
            Assert.True(_isRunning.Wait(LONG_WAIT), "The stand-in for the watcher did not start.");
        }

        public void Dispose()
        {
            _end.Cancel();
            _thread.Join();
            _end.Dispose();
            _isRunning.Dispose();
        }
    }
}
