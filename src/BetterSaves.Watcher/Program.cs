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

    private static readonly TimeSpan STOP_TIMEOUT = TimeSpan.FromMinutes(2.5);

    private static int Main(string[] arguments)
    {
        Func<int> run = ProgramRoles.Decide(arguments) switch
        {
            ProgramRole.Watcher => RunWatcher,
            ProgramRole.Stop => StopRunningWatcher,
            ProgramRole.Start => StartWatcherProcess,
            _ => throw new ArgumentOutOfRangeException(nameof(arguments), "Not expected: the program has no such role.")
        };

        return run();
    }

    private static int StartWatcherProcess()
    {
        try
        {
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
            BetterSavesPaths defaultPaths = BetterSavesPaths.Resolve(BetterSavesPaths.ResolveHomeDirectoryPath(), new BetterSavesOptions());
            new FileLog(defaultPaths.LogDirectoryPath, WATCHER_LOG_FILE_PREFIX, TimeProvider.System).Error(message, exception);
        }
        catch (Exception)
        {
            // The exit code still tells whoever asked.
        }
    }

    private static int StopRunningWatcher()
    {
        try
        {
            BetterSavesPaths defaultPaths = BetterSavesPaths.Resolve(BetterSavesPaths.ResolveHomeDirectoryPath(), new BetterSavesOptions());

            if (WatcherProcess.StopAndWait(defaultPaths, STOP_TIMEOUT))
            {
                return EXIT_CODE_OK;
            }

            // Opened no earlier, since a log creates the home folder and an uninstall must not.
            new FileLog(defaultPaths.LogDirectoryPath, WATCHER_LOG_FILE_PREFIX, TimeProvider.System)
                .Warning($"The watcher was asked to end before its program files are replaced or removed, and did not within {STOP_TIMEOUT.TotalSeconds:0} s.");
            return EXIT_CODE_FAILED;
        }
        catch (Exception)
        {
            return EXIT_CODE_FAILED;
        }
    }

    private static int RunWatcher()
    {
        RecentLog? log = null;

        try
        {
            string homeDirectoryPath = BetterSavesPaths.ResolveHomeDirectoryPath();
            BetterSavesPaths defaultPaths = BetterSavesPaths.Resolve(homeDirectoryPath, new BetterSavesOptions());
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
                using HelperUpdater? updater = WindowsInstaller.IsInstalled(AppContext.BaseDirectory)
                    ? new HelperUpdater(paths.UpdateDirectoryPath, timings, messageHandler, new WindowsInstaller(), log)
                    : null;
                using WatcherService watcherService = new(paths.HomeDirectoryPath, timings, TimeProvider.System, log, updater: updater);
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
