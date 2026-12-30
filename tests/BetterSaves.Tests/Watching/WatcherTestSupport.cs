using System.Diagnostics;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Installation;
using BetterSaves.Tests.GameIntegration;
using BetterSaves.Updating;
using BetterSaves.Watching;

namespace BetterSaves.Tests.Watching;

internal static class WatcherTestTimings
{
    /// <summary>
    /// For a test in which the mod never does what the watcher waits for.
    /// </summary>
    public static readonly TimeSpan SHORT_MOD_WAIT = TimeSpan.FromSeconds(1);

    // A slow computer can take seconds over an answer, and giving up on it makes another kind of backup.
    private static readonly TimeSpan PATIENT_MOD_WAIT = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The interval is an hour, so only the first backup of a test falls due by itself.
    /// </summary>
    public static readonly WatcherTimings FAST = new()
    {
        QuietBeforeCapture = TimeSpan.FromMilliseconds(150),
        QuietWaitTimeout = TimeSpan.FromSeconds(3),
        ClosedSaveQuiet = TimeSpan.FromMilliseconds(150),
        SaveAnswerTimeout = PATIENT_MOD_WAIT,
        LiveSaveProofTimeout = PATIENT_MOD_WAIT,
        ModStartTimeout = TimeSpan.Zero,
        MinimumBackupSpacing = TimeSpan.Zero,
        ActiveTick = TimeSpan.FromMilliseconds(50),
        IdleTick = TimeSpan.FromMilliseconds(50),
        MinimumTickSpacing = TimeSpan.FromMilliseconds(10),
        HeartbeatInterval = TimeSpan.FromMilliseconds(200),
        RestoreRetryInterval = TimeSpan.FromMilliseconds(50),
        StrandedSaveRetryInterval = TimeSpan.FromMilliseconds(50),
        BackupIntervalOverride = TimeSpan.FromHours(1)
    };
}

internal static class GameStandIn
{
    public const string LIVE_SAVE_MARKER_FILE_NAME = "map_t.bin";

    private const string DATABASE_FILE_NAME = "players.db";

    private static readonly string[] FULL_SAVE_MARKER_FILE_NAMES = ["map_ver.bin", "map.bin"];
    private static readonly byte[] CLOCK_AFTER_BACKGROUND_SAVE = [5, 6, 7, 8];

    /// <summary>
    /// The test process stands for the game, since it is certain to be running.
    /// </summary>
    public static string GetProcessName()
    {
        using Process currentProcess = Process.GetCurrentProcess();
        return currentProcess.ProcessName;
    }

    public static void WriteFullSave(TestWorkspace workspace, string otherFileName, byte[] otherFileContent)
    {
        foreach (string markerFileName in FULL_SAVE_MARKER_FILE_NAMES)
        {
            workspace.WriteSaveFile(markerFileName, [1, 2, 3, 4]);
        }

        workspace.WriteSaveFile(otherFileName, otherFileContent);
    }

    public static void WriteBackgroundSave(TestWorkspace workspace) =>
        workspace.WriteSaveFile(LIVE_SAVE_MARKER_FILE_NAME, CLOCK_AFTER_BACKGROUND_SAVE);

    /// <summary>
    /// The game keeps this file open for as long as it has the save loaded.
    /// </summary>
    public static FileStream OpenDatabase(TestWorkspace workspace) =>
        new(Path.Combine(workspace.SaveDirectoryPath, DATABASE_FILE_NAME), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

    /// <summary>
    /// Only a write after the mod's request can then count as the game's background save.
    /// </summary>
    public static void AgeTheClockFile(TestWorkspace workspace) =>
        File.SetLastWriteTimeUtc(Path.Combine(workspace.SaveDirectoryPath, LIVE_SAVE_MARKER_FILE_NAME), DateTime.UtcNow.AddHours(-1));
}

internal static class Waiting
{
    private const int POLL_MILLISECONDS = 50;

    private static readonly TimeSpan TIMEOUT = TimeSpan.FromSeconds(30);

    public static void Until(Func<bool> isReached, string failureMessage) =>
        For(() => isReached() ? failureMessage : null, failureMessage);

    public static TResult For<TResult>(Func<TResult?> tryGet, string failureMessage)
        where TResult : class
    {
        long waitStartedTimestamp = Stopwatch.GetTimestamp();

        while (Stopwatch.GetElapsedTime(waitStartedTimestamp) < TIMEOUT)
        {
            if (tryGet() is TResult result)
            {
                return result;
            }

            Thread.Sleep(POLL_MILLISECONDS);
        }

        throw new Xunit.Sdk.XunitException(failureMessage);
    }
}

internal static class SettingsFile
{
    /// <summary>
    /// A try fails while the watcher has the file open.
    /// </summary>
    public static void Save(TestWorkspace workspace, BetterSavesOptions options) =>
        Waiting.Until(() => TrySave(workspace, options), "The settings file could not be replaced.");

    private static bool TrySave(TestWorkspace workspace, BetterSavesOptions options)
    {
        try
        {
            BetterSavesOptionsStore.Save(BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath), options);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

internal sealed class RecordingLog : IBetterSavesLog
{
    private readonly Lock _linesLock = new();
    private readonly List<string> _lines = [];

    public void Info(string message) => Add($"INFO  {message}");

    public void Warning(string message) => Add($"WARN  {message}");

    public void Error(string message, Exception? exception = null) => Add($"ERROR {message} {exception}");

    public override string ToString()
    {
        lock (_linesLock)
        {
            return string.Join(Environment.NewLine, _lines);
        }
    }

    private void Add(string line)
    {
        lock (_linesLock)
        {
            _lines.Add(line);
        }
    }
}

internal sealed class RecordingFileExplorer : IFileExplorer
{
    public const string DIRECTORY_PREFIX = "folder ";

    public const string FILE_PREFIX = "file ";

    private readonly Lock _shownLock = new();
    private readonly List<string> _shownPaths = [];

    public bool IsBroken { get; set; }

    public IReadOnlyList<string> ShownPaths
    {
        get
        {
            lock (_shownLock)
            {
                return [.. _shownPaths];
            }
        }
    }

    public void ShowDirectory(string directoryPath) => Show(DIRECTORY_PREFIX + directoryPath);

    public void ShowFile(string filePath) => Show(FILE_PREFIX + filePath);

    private void Show(string shownPath)
    {
        if (IsBroken)
        {
            throw new System.ComponentModel.Win32Exception("The system cannot find the file specified.");
        }

        lock (_shownLock)
        {
            _shownPaths.Add(shownPath);
        }
    }
}

/// <summary>
/// It deletes what it takes, so that no test leaves anything in the Recycle Bin of whoever runs it.
/// </summary>
internal sealed class RecordingRecycleBin : IRecycleBin
{
    public const string FULL_TEXT = "The Recycle Bin is full.";

    private readonly Lock _takenLock = new();
    private readonly List<string> _takenPaths = [];

    /// <summary>
    /// Every file after this many is refused.
    /// </summary>
    public int Capacity { get; set; } = int.MaxValue;

    public IReadOnlyList<string> TakenPaths
    {
        get
        {
            lock (_takenLock)
            {
                return [.. _takenPaths];
            }
        }
    }

    public void Move(IReadOnlyList<string> filePaths)
    {
        lock (_takenLock)
        {
            foreach (string filePath in filePaths)
            {
                if (_takenPaths.Count >= Capacity)
                {
                    throw new IOException(FULL_TEXT);
                }

                File.Delete(filePath);
                _takenPaths.Add(filePath);
            }
        }
    }
}

/// <summary>
/// Stands for the start with Windows, so that no test changes how the PC of whoever runs it starts.
/// </summary>
internal sealed class StartupSwitchStandIn : IStartupSwitch
{
    private volatile bool _isOn = true;

    public bool IsBroken { get; set; }

    public bool? IsOn => _isOn;

    public void Turn(bool isOn)
    {
        if (IsBroken)
        {
            throw new IOException("Access is denied.");
        }

        _isOn = isOn;
    }
}

internal sealed class RunningWatcher : IDisposable
{
    private readonly TestWorkspace _workspace;
    private readonly RecordingLog _log = new();
    private readonly CancellationTokenSource _stopSource = new();
    private readonly WatcherService _service;
    private readonly Thread _thread;

    public RunningWatcher(TestWorkspace workspace, WatcherTimings timings, bool usesSettingsFile = false, HelperUpdater? updater = null, IStartupSwitch? startupSwitch = null)
    {
        _workspace = workspace;

        if (usesSettingsFile)
        {
            // With the defaults the watcher would work on the real game folder of whoever runs the tests.
            BetterSavesOptionsStore.Save(BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath), workspace.Options);
        }

        // A test must never open a window on the desktop or reach the real Recycle Bin.
        RecentLog log = new(_log, TimeProvider.System, workspace.RootPath, Environment.UserName);
        _service = new WatcherService(workspace.HomePath, timings, TimeProvider.System, log, usesSettingsFile ? null : workspace.Options, FileExplorer, RecycleBin, updater, startupSwitch);
        _thread = new Thread(() => _service.Run(_stopSource.Token)) { IsBackground = true };
        _thread.Start();
    }

    public string Log => _log.ToString();

    public RecordingFileExplorer FileExplorer { get; } = new();

    public RecordingRecycleBin RecycleBin { get; } = new();

    public List<BackupDescriptor> WaitForBackups(int expectedCount) => Waiting.For(
        () => _workspace.Repository.ListBackups(_workspace.Identity) is { } backups && backups.Count >= expectedCount ? backups : null,
        $"The watcher did not make {expectedCount} backup(s) in time. Its log:{Environment.NewLine}{_log}");

    public bool WaitForExit(TimeSpan timeout) => _thread.Join(timeout);

    public void Dispose()
    {
        _stopSource.Cancel();
        _thread.Join();
        _service.Dispose();
        _stopSource.Dispose();
    }
}

internal sealed class SaveWriterLoop : IDisposable
{
    private static readonly TimeSpan WRITE_INTERVAL = TimeSpan.FromMilliseconds(50);

    private readonly CancellationTokenSource _stopSource = new();
    private readonly Thread _thread;

    /// <summary>
    /// With more than one file it writes them one after another, over and over.
    /// </summary>
    public SaveWriterLoop(TestWorkspace workspace, string fileName, TimeSpan? writeInterval = null, int fileCount = 1)
    {
        CancellationToken stopToken = _stopSource.Token;

        _thread = new Thread(() =>
        {
            byte writeNumber = 0;

            while (!stopToken.IsCancellationRequested)
            {
                try
                {
                    workspace.WriteSaveFile(fileCount == 1 ? fileName : $"{writeNumber % fileCount}_{fileName}", [writeNumber++]);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // The watcher is reading the file, and the next write comes a moment later.
                }

                stopToken.WaitHandle.WaitOne(writeInterval ?? WRITE_INTERVAL);
            }
        })
        {
            IsBackground = true
        };
        _thread.Start();
    }

    public void Dispose()
    {
        _stopSource.Cancel();
        _thread.Join();
        _stopSource.Dispose();
    }
}

internal sealed class SimulatedGame : IDisposable
{
    public const string LUA_DIRECTORY_NAME = "Lua";

    private const int GAME_FRAME_MILLISECONDS = 20;

    private readonly TestWorkspace _workspace;
    private readonly string _luaDirectoryPath;
    private readonly bool _hasModStorage;
    private readonly string? _modDirectoryPath;
    private CancellationTokenSource _stopSource = new();
    private Thread? _frameThread;
    private bool _isBackgroundSaveAsked;

    public SimulatedGame(TestWorkspace workspace, bool hasModStorage = false, string? modDirectoryPath = null)
    {
        _workspace = workspace;
        _luaDirectoryPath = Path.Combine(workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME);
        _hasModStorage = hasModStorage;
        _modDirectoryPath = modDirectoryPath;
        Mod = LoadScripts();
    }

    /// <summary>
    /// <see cref="EnterMainMenu"/> and <see cref="LoadSave"/> load the scripts anew, so this is then another one.
    /// </summary>
    public ModScriptHost Mod { get; private set; }

    public void Start()
    {
        Mod.StartGame();
        RunFrames(static mod => mod.Tick());
    }

    public void EnterMainMenu()
    {
        StopFrames();
        Mod = LoadScripts();
        RunFrames(static mod => mod.FrontEndTick());
    }

    public void LoadSave()
    {
        StopFrames();
        Mod = LoadScripts();
        Start();
    }

    public void StopFrames()
    {
        _stopSource.Cancel();
        _frameThread?.Join();
        _frameThread = null;
        _stopSource.Dispose();
        _stopSource = new CancellationTokenSource();
    }

    /// <summary>
    /// The background save is written only after the frame that asks for it, or the watcher could take it for an earlier one, and never in a pause.
    /// </summary>
    public void SaveLivePart(string partName) => _isBackgroundSaveAsked |= partName == ModScriptHost.LIVE_SAVE_BACKGROUND_PART;

    public string WaitForDrawnText(string expectedPart) => Waiting.For(
        () => Mod.Draw() is string drawnText && drawnText.Contains(expectedPart, StringComparison.Ordinal) ? drawnText : null,
        $"The mod never showed a line with \"{expectedPart}\".");

    public string WaitForCornerText(string expectedPart) => Waiting.For(
        () =>
        {
            Mod.Draw();
            return Mod.DrawnTexts.Find(drawnText => drawnText.Text.Contains(expectedPart, StringComparison.Ordinal))?.Text;
        },
        $"The mod never drew a line with \"{expectedPart}\" in the corner.");

    public void Dispose()
    {
        _stopSource.Cancel();
        _frameThread?.Join();
        _stopSource.Dispose();
    }

    private ModScriptHost LoadScripts() =>
        new(_luaDirectoryPath, static () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), hasModStorage: _hasModStorage)
        {
            ModDirectoryPath = _modDirectoryPath,
            OnLiveSavePart = SaveLivePart
        };

    private void RunFrames(Action<ModScriptHost> runFrame)
    {
        ModScriptHost mod = Mod;
        CancellationToken stopToken = _stopSource.Token;

        _frameThread = new Thread(() =>
        {
            while (!stopToken.IsCancellationRequested)
            {
                runFrame(mod);

                if (_isBackgroundSaveAsked && !mod.IsPaused)
                {
                    _isBackgroundSaveAsked = false;
                    GameStandIn.WriteBackgroundSave(_workspace);
                }

                Thread.Sleep(GAME_FRAME_MILLISECONDS);
            }
        })
        {
            IsBackground = true
        };
        _frameThread.Start();
    }
}
