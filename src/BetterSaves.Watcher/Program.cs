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

    private static int Main(string[] arguments)
    {
        ProgramRole role = ProgramRoles.Decide(arguments);
        bool isResultShown = ProgramRoles.IsResultShown(arguments);

        Func<int> run = role switch
        {
            ProgramRole.Watcher => RunWatcher,
            ProgramRole.Stop => () => StopRunningWatcher(isResultShown ? SHOWN_STOP_TIMEOUT : STOP_TIMEOUT),
            ProgramRole.Start => StartWatcherProcess,
            _ => throw new ArgumentOutOfRangeException(nameof(arguments), "Not expected: the program has no such role.")
        };

        int exitCode = run();

        if (isResultShown && role != ProgramRole.Watcher)
        {
            ShowResult(role, exitCode == EXIT_CODE_OK);
        }

        return exitCode;
    }

    private static void ShowResult(ProgramRole role, bool hasWorked)
    {
        // A process that was started may still end at once, so only a watcher that runs counts.
        bool isAsAsked = hasWorked && (role != ProgramRole.Start || WatcherProcess.WaitUntilRunning(BetterSavesPaths.ResolveHomeDirectoryPath(), SHOWN_START_TIMEOUT));
        bool startsWithWindows = WindowsInstaller.IsInstalled(AppContext.BaseDirectory) && WindowsStartupSwitch.CreateForInstalledCopy().IsOn == true;

        MessageWindow.Show(PRODUCT_NAME, ProgramRoles.DescribeResult(role, isAsAsked, startsWithWindows), isWarning: !isAsAsked);
    }

    private static int StartWatcherProcess()
    {
        try
        {
            // A watcher that was too busy to stop would otherwise still end, though it is wanted again.
            _ = WatcherCommands.TryTakeStop(ResolveDefaultPaths().CommandDirectoryPath);
            WatcherProcess.Start(Environment.ProcessPath ?? throw new InvalidOperationException("Not expected: the program does not know its own file."));
            return EXIT_CODE_OK;
        }
        catch (Exception exception)
        {
            TryLogError("The watcher could not be started as a process of its own.", exception);
            return EXIT_CODE_FAILED;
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

    private static int StopRunningWatcher(TimeSpan timeout)
    {
        try
        {
            BetterSavesPaths defaultPaths = ResolveDefaultPaths();

            if (WatcherProcess.StopAndWait(defaultPaths, timeout))
            {
                return EXIT_CODE_OK;
            }

            // Opened no earlier, since a log creates the home folder and an uninstall must not.
            new FileLog(defaultPaths.LogDirectoryPath, WATCHER_LOG_FILE_PREFIX, TimeProvider.System)
                .Warning($"The watcher was asked to end and did not within {timeout.TotalSeconds:0} s.");
            return EXIT_CODE_FAILED;
        }
        catch (Exception)
        {
            return EXIT_CODE_FAILED;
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
