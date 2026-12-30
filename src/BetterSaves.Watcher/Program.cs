using System.Diagnostics;
using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Installation;
using BetterSaves.Updating;
using BetterSaves.Watching;

namespace BetterSaves.Watcher;

/// <summary>
/// An error that reaches Windows can open a box over the game, so every role catches its own.
/// </summary>
internal static class Program
{
    private const string WATCHER_LOG_FILE_PREFIX = "watcher";
    private const int EXIT_CODE_OK = 0;
    private const int EXIT_CODE_FAILED = 1;
    private const int EXIT_CODE_ALREADY_RUNNING = 2;
    private const string PRODUCT_NAME = "Better Saves";

    private static readonly TimeSpan STOP_TIMEOUT = TimeSpan.FromMinutes(2.5);

    // A player waits for the answer to these two, and a watcher that was asked to stop does so later too.
    private static readonly TimeSpan SHOWN_STOP_TIMEOUT = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SHOWN_START_TIMEOUT = TimeSpan.FromSeconds(20);

    // A watcher that has taken a stop is gone by then.
    private static readonly TimeSpan ENDING_TIMEOUT = TimeSpan.FromMilliseconds(500);

    private static int Main(string[] arguments)
    {
        ProgramRole role = ProgramRoles.Decide(arguments);

        if (role == ProgramRole.Watcher)
        {
            return RunWatcher();
        }

        bool isResultShown = ProgramRoles.IsResultShown(arguments);

        SwitchResult result = role switch
        {
            ProgramRole.Stop => StopRunningWatcher(isResultShown),
            ProgramRole.Start => StartWatcherProcess(isResultShown),
            _ => throw new ArgumentOutOfRangeException(nameof(arguments), "Not expected: the program has no such role.")
        };

        if (isResultShown && ProgramRoles.DescribeResult(role, result) is string text)
        {
            MessageWindow.Show(PRODUCT_NAME, text, isWarning: result == SwitchResult.Failed);
        }

        return result == SwitchResult.Failed ? EXIT_CODE_FAILED : EXIT_CODE_OK;
    }

    private static SwitchResult StartWatcherProcess(bool isResultShown)
    {
        try
        {
            BetterSavesPaths defaultPaths = ResolveDefaultPaths();

            // A watcher that was too busy to stop would otherwise still end, though it is wanted again.
            bool wasStopTakenBack = WatcherCommands.TryTakeStop(defaultPaths.CommandDirectoryPath);

            if (isResultShown && !WatcherProcess.WaitUntilEnded(defaultPaths.HomeDirectoryPath, ENDING_TIMEOUT))
            {
                return wasStopTakenBack ? SwitchResult.Done : SwitchResult.AlreadySo;
            }

            WatcherProcess.Start(Environment.ProcessPath ?? throw new InvalidOperationException("Not expected: the program does not know its own file."));

            // A process that was started may still end at once, so only a watcher that runs counts.
            bool isAsAsked = !isResultShown || WatcherProcess.WaitUntilRunning(defaultPaths.HomeDirectoryPath, SHOWN_START_TIMEOUT);
            return isAsAsked ? SwitchResult.Done : SwitchResult.Failed;
        }
        catch (Exception exception)
        {
            TryLogError("The watcher could not be started as a process of its own.", exception);
            return SwitchResult.Failed;
        }
    }

    private static void TryLogError(string message, Exception exception)
    {
        try
        {
            new FileLog(ResolveDefaultPaths().LogDirectoryPath, WATCHER_LOG_FILE_PREFIX, TimeProvider.System).Error(message, exception);
        }
        catch (Exception)
        {
            // The exit code still tells whoever asked.
        }
    }

    private static SwitchResult StopRunningWatcher(bool isResultShown)
    {
        TimeSpan timeout = isResultShown ? SHOWN_STOP_TIMEOUT : STOP_TIMEOUT;

        try
        {
            BetterSavesPaths defaultPaths = ResolveDefaultPaths();
            SwitchResult result = WatcherProcess.StopAndWait(defaultPaths, timeout);

            if (result != SwitchResult.Failed)
            {
                return result;
            }

            // A start that came during the wait has taken the stop back, so the watcher goes on as the player wants.
            if (isResultShown && !WatcherCommands.IsStopRequested(defaultPaths.CommandDirectoryPath))
            {
                return SwitchResult.Done;
            }

            // Opened no earlier, since a log creates the home folder and an uninstall must not.
            new FileLog(defaultPaths.LogDirectoryPath, WATCHER_LOG_FILE_PREFIX, TimeProvider.System)
                .Warning($"The watcher was asked to end and did not within {timeout.TotalSeconds:0} s.");
            return SwitchResult.Failed;
        }
        catch (Exception)
        {
            return SwitchResult.Failed;
        }
    }

    private static BetterSavesPaths ResolveDefaultPaths() =>
        BetterSavesPaths.Resolve(BetterSavesPaths.ResolveHomeDirectoryPath(), new BetterSavesOptions());

    private static int RunWatcher()
    {
        RecentLog? log = null;

        try
        {
            BetterSavesPaths defaultPaths = ResolveDefaultPaths();
            FileLog logFile = new(defaultPaths.LogDirectoryPath, WATCHER_LOG_FILE_PREFIX, TimeProvider.System);
            log = new RecentLog(logFile, TimeProvider.System, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);

            LeaveStartDirectory();
            LowerPriority();

            if (!TryWatch(defaultPaths, logFile, log))
            {
                return EXIT_CODE_ALREADY_RUNNING;
            }

            return EXIT_CODE_OK;
        }
        catch (Exception exception)
        {
            log?.Error("The watcher ended because of an error.", exception);
            return EXIT_CODE_FAILED;
        }
    }

    private static bool TryWatch(BetterSavesPaths paths, FileLog logFile, RecentLog log)
    {
        CrossProcessLock singleInstanceLock;

        try
        {
            singleInstanceLock = CrossProcessLock.Acquire(WatcherService.SINGLE_INSTANCE_LOCK_PURPOSE, paths.HomeDirectoryPath, TimeSpan.Zero);
        }
        catch (TimeoutException)
        {
            return false;
        }

        using (singleInstanceLock)
        {
            using CancellationTokenSource shutdownSource = new();
            EventHandler cancelOnProcessExit = (_, _) => shutdownSource.Cancel();
            AppDomain.CurrentDomain.ProcessExit += cancelOnProcessExit;

            try
            {
                WatcherTimings timings = new();
                using SocketsHttpHandler messageHandler = new();
                bool isInstalled = WindowsInstaller.IsInstalled(AppContext.BaseDirectory);
                using HelperUpdater? updater = isInstalled
                    ? new HelperUpdater(paths.UpdateDirectoryPath, timings, messageHandler, new WindowsInstaller(), log)
                    : null;
                WindowsStartupSwitch? startupSwitch = isInstalled ? WindowsStartupSwitch.CreateForInstalledCopy() : null;
                using WatcherService watcherService = new(paths.HomeDirectoryPath, timings, TimeProvider.System, log, updater: updater, startupSwitch: startupSwitch);
                logFile.DeleteOldFiles(watcherService.LogRetentionDays);
                watcherService.Run(shutdownSource.Token);
                return true;
            }
            finally
            {
                // The event is also raised at a normal end, and cancelling the disposed source then would be a crash.
                AppDomain.CurrentDomain.ProcessExit -= cancelOnProcessExit;
            }
        }
    }

    /// <summary>
    /// Otherwise the folder it was started from could not be moved or deleted while it runs.
    /// </summary>
    private static void LeaveStartDirectory() => Directory.SetCurrentDirectory(Environment.SystemDirectory);

    private static void LowerPriority()
    {
        using Process currentProcess = Process.GetCurrentProcess();
        currentProcess.PriorityClass = ProcessPriorityClass.BelowNormal;
    }
}
