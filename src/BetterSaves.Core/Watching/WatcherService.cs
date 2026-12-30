using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using BetterSaves.Capture;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Installation;
using BetterSaves.Restore;
using BetterSaves.Storage;
using BetterSaves.Updating;

namespace BetterSaves.Watching;

/// <summary>
/// Its state belongs to the thread that calls <see cref="Run"/>, so a file event may only set a signal.
/// </summary>
public sealed class WatcherService : IDisposable
{
    /// <summary>
    /// The watcher program must hold this lock, one per home folder, for as long as it runs.
    /// </summary>
    public const string SINGLE_INSTANCE_LOCK_PURPOSE = "Watcher";

    private const string NOTICE_TIME_FORMAT = "HH:mm";

    private const string COMMAND_TOO_OLD_TEXT = "Better Saves was not running when you asked. Try again.";
    private const string WATCHER_RESTARTED_TEXT = "Better Saves was restarted before it had finished. Nothing was changed. Try again.";
    private const string UNKNOWN_SAVE_TEXT = "Better Saves does not know this save yet. Try again in a moment.";
    private const string SAVE_GONE_TEXT = "This save is gone, so no backup was made.";
    private const string BACKUP_GONE_TEXT = "That backup no longer exists.";
    private const string BACKUP_DAMAGED_TEXT = "That backup is damaged and was not restored. Pick another one.";
    private const string SAVE_NOT_RELEASED_TEXT = "The game did not close the save in time. Nothing was changed.";
    private const string COMMAND_WITHDRAWN_TEXT = "The game stopped waiting for Better Saves. Nothing was changed.";
    private const string FOLDER_NOT_SHOWN_TEXT = "Better Saves could not open File Explorer.";
    private const string SAVE_STILL_THERE_TEXT = "This save is still there. Its backups were not deleted.";
    private const string BACKUPS_GONE_TEXT = "These backups no longer exist.";
    private const string BACKUPS_PARTLY_DELETED_TEXT = "Some of the backups could not be deleted. Try again.";
    private const string BACKUPS_NOT_RECYCLED_TEXT = "Windows cannot move these backups to the Recycle Bin. Use Open folder and delete them there.";
    private const string START_NOT_CHANGED_TEXT = "Better Saves could not change its start with Windows. Install the helper again.";

    private static readonly TimeSpan MOD_REPLY_POLL_INTERVAL = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan GAME_EXIT_CHECK_INTERVAL = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan QUIET_POLL_INTERVAL = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan USAGE_PROBE_INTERVAL = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GAME_START_TOLERANCE = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan STATUS_REFRESH_INTERVAL = TimeSpan.FromSeconds(30);

    // A FAT drive keeps write times only to two seconds.
    private static readonly TimeSpan FULL_SAVE_MARKER_TOLERANCE = TimeSpan.FromSeconds(2);

    // The game writes these two files in every full save and at no other time.
    private static readonly string[] FULL_SAVE_MARKER_FILE_NAMES = ["map_ver.bin", "map.bin"];

    // The game's background save writes this file once the changed pieces of the map are written.
    private const string LIVE_SAVE_MARKER_FILE_NAME = "map_t.bin";
    private const string FAT_DRIVE_FORMAT_PREFIX = "FAT";
    private static readonly TimeSpan LIVE_SAVE_PROOF_POLL_INTERVAL = TimeSpan.FromMilliseconds(100);

    // A write's stamp can read a little early, yet a wide margin would let an earlier background save pass.
    private static readonly TimeSpan LIVE_SAVE_MARKER_TOLERANCE = TimeSpan.FromMilliseconds(50);

    private readonly string _homeDirectoryPath;
    private readonly WatcherTimings _timings;
    private readonly TimeProvider _timeProvider;
    private readonly RecentLog _log;
    private readonly IFileExplorer _fileExplorer;
    private readonly IRecycleBin _recycleBin;
    private readonly HelperUpdater? _updater;
    private readonly IStartupSwitch? _startupSwitch;
    private readonly bool _hasFixedOptions;
    private readonly AutoResetEvent _wakeSignal = new(initialState: false);
    private readonly AutoResetEvent _modSignal = new(initialState: false);
    private readonly Dictionary<SaveIdentity, SaveSession> _sessionMap = [];
    private readonly BackupCatalog _backupCatalog = new();
    private readonly AnnouncementWriter _announcementWriter;
    private readonly DateTimeOffset _startedUtc;

    private BetterSavesOptions _options;
    private BetterSavesPaths _paths;
    private BackupRepository _repository;
    private SaveRestorer _restorer;
    private GoneSaveBackups _goneSaveBackups;
    private ModChannel _modChannel;
    private BackupPictureStore _pictureStore;
    private SaveActivityMonitor? _activityMonitor;
    private FileSystemWatcher? _commandWatcher;
    private FileSystemWatcher? _modChannelWatcher;
    private FileSystemWatcher? _modStorageChannelWatcher;
    private DateTime _configurationWriteTimeUtc;
    private DateTimeOffset _lastHeartbeatUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastStatusUtc = DateTimeOffset.MinValue;
    private WatcherStatus _status = new();
    private string _greetedModSessionId = string.Empty;
    private long _reportedSettingsFailureRevision;
    private long _unresponsiveModReportUnixMilliseconds;
    private long _requestId;
    private long _requestUnixMilliseconds;

    // A live save with an older request id was asked for by an earlier run, and the mod's report can still hold it.
    private long _firstRequestIdOfRun;
    private long _loggedLiveSaveFramesRequestId;
    private long _noticeId;
    private ModNoticeKind _noticeKind;
    private string _noticeText = string.Empty;
    private bool _hasUnwrittenAnnouncement;
    private bool _isBackupDue;
    private List<BackupListing> _publishedBackupListings = [];
    private DateTimeOffset _lastBackupListCheckUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastDeletedGameCheckUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastStrandedSaveAttemptUtc = DateTimeOffset.MinValue;
    private long _backupListRevision;
    private bool _isBackupListStale = true;
    private long _commandId;
    private ModCommandState _commandState;
    private string _commandText = string.Empty;
    private SaveSession? _backupCommandSession;
    private PendingRestore? _pendingRestore;
    private bool _isStatusDirty = true;
    private bool _isStopRequested;
    private bool _hasStopped;

    /// <summary>
    /// With <paramref name="fixedOptions"/> the settings file is never read, so only tests pass them.
    /// </summary>
    public WatcherService(
        string homeDirectoryPath,
        WatcherTimings timings,
        TimeProvider timeProvider,
        RecentLog log,
        BetterSavesOptions? fixedOptions = null,
        IFileExplorer? fileExplorer = null,
        IRecycleBin? recycleBin = null,
        HelperUpdater? updater = null,
        IStartupSwitch? startupSwitch = null)
    {
        _homeDirectoryPath = homeDirectoryPath;
        _timings = timings;
        _timeProvider = timeProvider;
        _log = log;
        _fileExplorer = fileExplorer ?? new WindowsFileExplorer();
        _recycleBin = recycleBin ?? new WindowsRecycleBin();
        _updater = updater;
        _startupSwitch = startupSwitch;
        _hasFixedOptions = fixedOptions is not null;
        _startedUtc = timeProvider.GetUtcNow();
        _options = fixedOptions ?? LoadOptionsOrDefaults();
        _paths = BetterSavesPaths.Resolve(homeDirectoryPath, _options);
        _repository = new BackupRepository(_paths, _options, log, timeProvider);
        _restorer = new SaveRestorer(_paths, _repository, log);
        _goneSaveBackups = CreateGoneSaveBackups();
        _modChannel = new ModChannel(_paths.ModChannelDirectoryPath, _paths.ModStorageChannelDirectoryPath);
        _pictureStore = new BackupPictureStore(_paths.ModChannelDirectoryPath, log);
        _announcementWriter = new AnnouncementWriter(timings, timeProvider, log);

        // Not left to the first pass, or an error that comes before it would never reach the game.
        log.UseChannel(_modChannel);
    }

    public int LogRetentionDays => _options.LogRetentionDays;

    private TimeSpan BackupInterval => _timings.BackupIntervalOverride ?? _options.BackupInterval;

    private string SettingsSummary =>
        $"every {IntervalText.Describe(BackupInterval)}, keeping {_options.MaxBackupCount} recent and {_options.DailyBackupCount} daily backups";

    public static bool IsRunningFor(string homeDirectoryPath) =>
        CrossProcessLock.IsHeld(SINGLE_INSTANCE_LOCK_PURPOSE, homeDirectoryPath);

    public void Run(CancellationToken cancellationToken)
    {
        _log.Info($"Watcher started. Home {_homeDirectoryPath}, saves {_paths.SavesRootPath}, backups {_paths.BackupRootPath}, {SettingsSummary}.");
        Initialize();

        // The run before may have told the game that it ended.
        AnnounceToGame();

        // The first pass can take seconds over a backup, and the status must not wait for it.
        PublishStatus(GameProcessProbe.Find(_options.GameProcessName), ReadModReport());

        WaitHandle[] waitHandles = [_wakeSignal, cancellationToken.WaitHandle];

        while (!cancellationToken.IsCancellationRequested && !_isStopRequested)
        {
            long tickStartedTimestamp = Stopwatch.GetTimestamp();
            TimeSpan nextDelay;

            try
            {
                nextDelay = Tick(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                _log.Error("One pass of the watcher failed. It carries on.", exception);
                nextDelay = _timings.ActiveTick;
            }

            if (_isStopRequested)
            {
                break;
            }

            WaitHandle.WaitAny(waitHandles, nextDelay);

            TimeSpan sinceTickStart = Stopwatch.GetElapsedTime(tickStartedTimestamp);

            if (sinceTickStart < _timings.MinimumTickSpacing)
            {
                cancellationToken.WaitHandle.WaitOne(_timings.MinimumTickSpacing - sinceTickStart);
            }
        }

        GiveUpPendingRestore();
        SayGoodbye();
        _log.Info("Watcher stopped.");
    }

    public void Dispose()
    {
        _announcementWriter.Dispose();
        _activityMonitor?.Dispose();
        _commandWatcher?.Dispose();
        _modChannelWatcher?.Dispose();
        _modStorageChannelWatcher?.Dispose();
        _wakeSignal.Dispose();
        _modSignal.Dispose();
    }

    /// <summary>
    /// Returns how long the loop may sleep when nothing wakes it.
    /// </summary>
    internal TimeSpan Tick(CancellationToken cancellationToken)
    {
        _announcementWriter.BeginLook();

        try
        {
            return LookOnce(cancellationToken);
        }
        finally
        {
            if (_announcementWriter.EndLook())
            {
                WriteAnnouncement();
            }
        }
    }

    private TimeSpan LookOnce(CancellationToken cancellationToken)
    {
        ReloadOptionsIfChanged();
        TakeSettingsFromGame();
        EnsureListeners();
        TakeStopRequest();

        if (_isStopRequested)
        {
            return TimeSpan.Zero;
        }

        bool isRestoreUnderWay = LookAfterCutOffRestores();
        AbsorbActivity();

        GameProcessInfo? game = GameProcessProbe.Find(_options.GameProcessName);
        ModReport? modReport = ReadModReport();
        GreetMod(game, modReport);
        LogLiveSaveFramesOnce(modReport);
        TakeModCommand(game, cancellationToken);
        PutPendingRestoreInPlace(modReport, cancellationToken);

        // Before the backups, since a fault in them may be what the update mends.
        FollowUpdate(game, modReport);

        // Before the backups, since a busy watcher renews the last announcement, which must be one of this run.
        WriteHeartbeatIfDue(game);

        bool hasPendingWork = isRestoreUnderWay || _updater is { IsUnderWay: true };
        _isBackupDue = false;

        // No save may be added from here on, or the map would change while it is walked.
        foreach (SaveSession session in _sessionMap.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ProcessSession(session, game, modReport, cancellationToken))
            {
                hasPendingWork = true;

                // A save whose backups keep failing must not hold back the update that may mend them.
                _isBackupDue |= session.ConsecutiveFailureCount == 0;
            }
        }

        LookAfterGoneSaves();
        PublishBackupList(game);
        WriteHeartbeatIfDue(game);
        PublishStatus(game, modReport);

        if (_pendingRestore is not null)
        {
            return _timings.RestoreRetryInterval;
        }

        return game is not null || hasPendingWork ? _timings.ActiveTick : _timings.IdleTick;
    }

    private void Initialize()
    {
        Directory.CreateDirectory(_paths.CommandDirectoryPath);

        // A request that an earlier run never took must not end this one.
        _ = WatcherCommands.TryTakeStop(_paths.CommandDirectoryPath);

        try
        {
            int unfinishedCount = _repository.DeleteUnfinishedBackups();

            if (unfinishedCount > 0)
            {
                _log.Warning($"Removed {unfinishedCount} backup(s) that were never finished.");
            }

            // Before the saves are first listed, since a restore that was cut off may still hold one in staging.
            _restorer.RecoverInterruptedRestores();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
        {
            _log.Warning($"What an earlier run left unfinished could not be cleaned up: {exception.Message}");
        }

        _updater?.Resume();
        ResumeAnnouncedCommand();
        RescanSaves();
    }

    /// <summary>
    /// A new run must neither take an old command again nor leave the game waiting for its answer.
    /// </summary>
    private void ResumeAnnouncedCommand()
    {
        if (_modChannel.TryReadAnnouncedCommand() is not AnnouncedCommand announcedCommand)
        {
            return;
        }

        _commandId = announcedCommand.CommandId;
        _commandState = announcedCommand.State;
        _commandText = announcedCommand.Text;

        if (_commandState is ModCommandState.Working or ModCommandState.Ready)
        {
            AnswerCommand(ModCommandState.Failed, WATCHER_RESTARTED_TEXT);
        }
    }

    private BetterSavesOptions LoadOptionsOrDefaults()
    {
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(_homeDirectoryPath);

        try
        {
            BetterSavesOptions loadedOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);
            _configurationWriteTimeUtc = File.GetLastWriteTimeUtc(configurationFilePath);
            return loadedOptions;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _log.Error("The settings file could not be read. The watcher runs with the default settings until it is fixed.", exception);
            return new BetterSavesOptions();
        }
    }

    private void ReloadOptionsIfChanged()
    {
        if (_hasFixedOptions)
        {
            return;
        }

        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(_homeDirectoryPath);
        DateTime writeTimeUtc = File.Exists(configurationFilePath) ? File.GetLastWriteTimeUtc(configurationFilePath) : default;

        if (writeTimeUtc == _configurationWriteTimeUtc)
        {
            return;
        }

        // Remembered first, so a broken file is reported once and not on every pass.
        _configurationWriteTimeUtc = writeTimeUtc;

        try
        {
            BetterSavesOptions reloadedOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);
            _configurationWriteTimeUtc = File.GetLastWriteTimeUtc(configurationFilePath);
            ApplyOptions(reloadedOptions);
            _log.Info($"Settings reloaded: {SettingsSummary}.");
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _log.Error("The changed settings file could not be read. The watcher keeps its previous settings.", exception);
            RememberError($"The settings file is not valid: {exception.Message}");
        }
    }

    private void TakeSettingsFromGame()
    {
        if (_hasFixedOptions)
        {
            return;
        }

        ModSettingsChange? change = _modChannel.TryReadSettingsChange();

        if (change is null || !change.HasSettings || change.Revision <= _options.ModSettingsRevision)
        {
            return;
        }

        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(_homeDirectoryPath);

        try
        {
            // Read again, so the change lands on what the file holds now and a broken file is reported, not replaced.
            BetterSavesOptions fileOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);
            BetterSavesOptions changedOptions = change.ApplyTo(fileOptions);

            BetterSavesOptionsStore.Save(configurationFilePath, changedOptions);
            _configurationWriteTimeUtc = File.GetLastWriteTimeUtc(configurationFilePath);

            // Before the answer to the game, which says how it starts now.
            bool isStartAsWanted = TryChangeStart(change.StartsWithWindows);
            ApplyOptions(changedOptions);

            if (!isStartAsWanted)
            {
                // After the answer, or the game's own line about the settings would take its place.
                ShowNotice(START_NOT_CHANGED_TEXT, ModNoticeKind.Warning);
            }

            string changeDescription = InGameSettings.DescribeChanges(fileOptions, changedOptions);

            if (changeDescription.Length > 0)
            {
                _log.Info($"Settings changed in the game: {changeDescription}. Now {SettingsSummary}.");
            }
            else if (change.StartsWithWindows is null)
            {
                _log.Info("The settings sent from the game are the ones already in force.");
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (_reportedSettingsFailureRevision != change.Revision)
            {
                _reportedSettingsFailureRevision = change.Revision;
                _log.Error("A settings change made in the game could not be written into the settings file. It is tried again until it works.", exception);
                RememberError($"A settings change made in the game could not be saved: {exception.Message}");
            }
        }
    }

    private bool TryChangeStart(bool? isWanted)
    {
        if (_startupSwitch is null || isWanted is not bool startsWithWindows || startsWithWindows == _startupSwitch.IsOn)
        {
            return true;
        }

        try
        {
            _startupSwitch.Turn(startsWithWindows);
            _log.Info(startsWithWindows ? "Better Saves starts with Windows again." : "Better Saves no longer starts with Windows.");
            return true;
        }
        catch (IOException exception)
        {
            _log.Warning($"The start with Windows could not be changed: {exception.Message}");
            return false;
        }
    }

    private void ApplyOptions(BetterSavesOptions changedOptions)
    {
        BetterSavesPaths changedPaths = BetterSavesPaths.Resolve(_homeDirectoryPath, changedOptions);
        bool havePathsChanged = changedPaths != _paths;

        if (havePathsChanged)
        {
            // With the old paths still in place, since the unpacked backup lies beside the old saves.
            GiveUpPendingRestore();
        }

        _options = changedOptions;
        _paths = changedPaths;
        _repository = new BackupRepository(_paths, _options, _log, _timeProvider);
        _restorer = new SaveRestorer(_paths, _repository, _log);
        _goneSaveBackups = CreateGoneSaveBackups();
        _lastDeletedGameCheckUtc = DateTimeOffset.MinValue;
        _isStatusDirty = true;
        _isBackupListStale = true;

        if (havePathsChanged)
        {
            _modChannel = new ModChannel(_paths.ModChannelDirectoryPath, _paths.ModStorageChannelDirectoryPath);
            _pictureStore = new BackupPictureStore(_paths.ModChannelDirectoryPath, _log);
            DisposeListeners();
            _sessionMap.Clear();
            _backupCommandSession = null;
            RescanSaves();
        }

        AnnounceToGame();
    }

    private GoneSaveBackups CreateGoneSaveBackups() =>
        new(_paths, _options, _timings, _repository, _restorer, _recycleBin, _timeProvider, _log);

    private void EnsureListeners()
    {
        if (_activityMonitor is { HasFailed: true })
        {
            _activityMonitor.Dispose();
            _activityMonitor = null;
        }

        if (_activityMonitor is null && Directory.Exists(_paths.SavesRootPath))
        {
            _activityMonitor = new SaveActivityMonitor(_paths.SavesRootPath, WakeUp, _log, _timeProvider);
            RescanSaves();
        }

        _commandWatcher ??= TryListen(_paths.CommandDirectoryPath, _wakeSignal);

        // Only the game makes its Lua folder and the mod's storage, so nothing is made here until they exist.
        if (_modChannelWatcher is null && Directory.Exists(Path.GetDirectoryName(_paths.ModChannelDirectoryPath)))
        {
            Directory.CreateDirectory(_paths.ModChannelDirectoryPath);
            _log.UseChannel(_modChannel);
            _modChannelWatcher = TryListen(_paths.ModChannelDirectoryPath, _modSignal, alsoWake: _wakeSignal);
        }

        if (_modStorageChannelWatcher is null && Directory.Exists(_paths.ModStorageRootPath))
        {
            Directory.CreateDirectory(_paths.ModStorageChannelDirectoryPath);
            _modStorageChannelWatcher = TryListen(_paths.ModStorageChannelDirectoryPath, _modSignal, alsoWake: _wakeSignal);

            // The game reads the list there first from now on, so it must not wait for the next refresh.
            _isBackupListStale |= _modStorageChannelWatcher is not null;
        }
    }

    private void DisposeListeners()
    {
        _activityMonitor?.Dispose();
        _activityMonitor = null;
        _modChannelWatcher?.Dispose();
        _modChannelWatcher = null;
        _modStorageChannelWatcher?.Dispose();
        _modStorageChannelWatcher = null;
    }

    private FileSystemWatcher? TryListen(string directoryPath, AutoResetEvent signal, AutoResetEvent? alsoWake = null)
    {
        if (!Directory.Exists(directoryPath))
        {
            return null;
        }

        try
        {
            FileSystemWatcher directoryWatcher = new(directoryPath)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };

            FileSystemEventHandler onChange = (_, eventArguments) =>
            {
                // Otherwise a pass that fails would bring on the next one by logging its error.
                if (eventArguments.Name != ModProtocol.LOG_FILE_NAME)
                {
                    SetUnlessDisposed(signal);
                    SetUnlessDisposed(alsoWake);
                }
            };

            directoryWatcher.Changed += onChange;
            directoryWatcher.Created += onChange;
            directoryWatcher.Renamed += (_, _) =>
            {
                SetUnlessDisposed(signal);
                SetUnlessDisposed(alsoWake);
            };
            directoryWatcher.EnableRaisingEvents = true;
            return directoryWatcher;
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _log.Warning($"Could not listen to {directoryPath}: {exception.Message}");
            return null;
        }
    }

    private void WakeUp() => SetUnlessDisposed(_wakeSignal);

    private static void SetUnlessDisposed(AutoResetEvent? signal)
    {
        try
        {
            signal?.Set();
        }
        catch (ObjectDisposedException)
        {
            // A file event can still arrive once the watcher is disposed, when nobody is left to wake.
        }
    }

    private void TakeStopRequest()
    {
        if (WatcherCommands.TryTakeStop(_paths.CommandDirectoryPath))
        {
            _log.Info("Stop requested.");
            _isStopRequested = true;
        }
    }

    /// <summary>
    /// Another program can end in the middle of a restore at any time, such as the command line tool when its window is closed.
    /// Returns true while the loop must look again soon.
    /// </summary>
    private bool LookAfterCutOffRestores()
    {
        if (_timeProvider.GetUtcNow() - _lastStrandedSaveAttemptUtc < _timings.StrandedSaveRetryInterval)
        {
            return true;
        }

        try
        {
            RestoreActivity activity = _restorer.FindActivity();

            if (activity != RestoreActivity.CutOff)
            {
                return activity == RestoreActivity.UnderWay;
            }

            _restorer.RecoverInterruptedRestores();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
        {
            _log.Warning($"A save that a cut-off go-back left out of its folder could not be brought back: {exception.Message}");
        }

        _lastStrandedSaveAttemptUtc = _timeProvider.GetUtcNow();
        return true;
    }

    private void RescanSaves()
    {
        foreach (SaveIdentity identity in SaveLocator.ListSaves(_paths, _options))
        {
            try
            {
                SaveSession session = GetOrAddSession(identity);
                DateTimeOffset? newestWriteUtc = SaveLocator.FindNewestWriteUtc(_paths.GetSaveDirectoryPath(identity));

                if (newestWriteUtc > session.LastChangeUtc)
                {
                    session.LastChangeUtc = newestWriteUtc.Value;
                }
            }
            catch (Exception exception)
            {
                // Whatever is wrong with one save, the others must still be backed up.
                _log.Error($"{identity} could not be looked through.", exception);
            }
        }
    }

    private void AbsorbActivity()
    {
        if (_activityMonitor is null)
        {
            return;
        }

        if (_activityMonitor.ConsumeMissedEvents())
        {
            RescanSaves();
        }

        foreach (SaveIdentity seenIdentity in _activityMonitor.GetSeenSaves())
        {
            if (!_sessionMap.ContainsKey(seenIdentity)
                && !SaveLocator.IsExcludedGameMode(seenIdentity.GameMode, _options)
                && Directory.Exists(_paths.GetSaveDirectoryPath(seenIdentity)))
            {
                GetOrAddSession(seenIdentity);
            }
        }

        foreach (SaveSession session in _sessionMap.Values)
        {
            DateTimeOffset? lastActivityUtc = _activityMonitor.GetLastActivityUtc(session.Identity);

            if (lastActivityUtc > session.LastChangeUtc)
            {
                session.LastChangeUtc = lastActivityUtc.Value;
            }
        }
    }

    private SaveSession GetOrAddSession(SaveIdentity identity)
    {
        if (_sessionMap.TryGetValue(identity, out SaveSession? existingSession))
        {
            return existingSession;
        }

        SaveSession newSession = new(identity);
        _sessionMap[identity] = newSession;

        List<BackupDescriptor> backups = _repository.ListBackups(identity);

        if (backups.Count == 0)
        {
            return newSession;
        }

        // The file name has the start of the copy only to the second.
        newSession.LastBackupUtc = BackupVerifier.TryReadManifest(backups[0].FilePath)?.CreatedUtc ?? ToUtc(backups[0].CreatedLocal);

        return newSession;
    }

    private static DateTimeOffset ToUtc(DateTime localTime) => new(localTime.ToUniversalTime(), TimeSpan.Zero);

    private bool ProcessSession(SaveSession session, GameProcessInfo? game, ModReport? modReportOfThisLook, CancellationToken cancellationToken)
    {
        // The restore keeps what the game still writes here, in its safety backup.
        if (_pendingRestore is PendingRestore pendingRestore && pendingRestore.StagedRestore.Backup.Identity == session.Identity)
        {
            return true;
        }

        if (!Directory.Exists(_paths.GetSaveDirectoryPath(session.Identity)))
        {
            return false;
        }

        bool hasUnsavedChanges = session.LastBackupUtc is not DateTimeOffset lastBackupUtc || session.LastChangeUtc > lastBackupUtc;

        bool isFullSaveWelcomeHere = modReportOfThisLook is not null
            && modReportOfThisLook.IsFullSaveWelcome
            && modReportOfThisLook.Identity == session.Identity;

        // BackupPlanner.cs plans nothing without one of these three.
        if (!hasUnsavedChanges && !session.HasManualRequest && !isFullSaveWelcomeHere)
        {
            return false;
        }

        // Read again, since the mod may have written since the pass began.
        ModReport? modReport = ReadModReport();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool isModActive = IsModActive(session.Identity, game, modReport);
        bool isSaveLoaded = IsSaveLoaded(session, game, isModActive, now);
        session.WithoutModSinceUtc = isSaveLoaded && !isModActive ? session.WithoutModSinceUtc ?? session.LastChangeUtc : null;

        SaveSituation situation = new()
        {
            HasUnsavedChanges = hasUnsavedChanges,
            TimeSinceLastBackup = now - session.LastBackupUtc,
            QuietFor = now - session.LastChangeUtc,
            IsSaveLoaded = isSaveLoaded,
            IsModActive = isModActive,
            WrittenWithoutModFor = session.LastChangeUtc - session.WithoutModSinceUtc,
            PlayerState = isModActive && modReport is not null ? modReport.PlayerState : PlayerState.Unknown,
            HasManualRequest = session.HasManualRequest,
            HasUnbackedGameSave = isModActive
                && modReport is not null
                && modReport.LastFullSaveUnixMilliseconds > (session.LastBackupUtc?.ToUnixTimeMilliseconds() ?? 0),
            IsFullSaveWelcome = isModActive && modReport is not null && modReport.IsFullSaveWelcome,
            IsGamePaused = isModActive && modReport is not null && modReport.IsGamePaused,
            ConsecutiveFailureCount = session.ConsecutiveFailureCount,
            TimeSinceLastFailure = now - session.LastFailureUtc
        };

        BackupPlan plan = BackupPlanner.Plan(situation, BackupInterval, _timings);

        if (plan.Step == BackupStep.AskModToSave && situation.IsFullSaveWelcome && !situation.HasManualRequest)
        {
            _log.Info($"The character in {session.Identity} sleeps or the game stands paused, so its stop goes unfelt: the mod is asked for the game's full save now.");
        }

        Action executeStep = plan.Step switch
        {
            BackupStep.Wait => static () => { },
            BackupStep.CaptureClosed => () => RunBackup(session, plan.Kind, SaveCompleteness.Closed, DescribeClosedSave(session, modReport), cancellationToken),
            BackupStep.CaptureHot => () => CaptureHot(session, plan.Kind, game, isModActive ? modReport?.Game : null, cancellationToken),
            BackupStep.CaptureAfterGameSave => () => CaptureAfterQuiet(session, plan.Kind, SaveCompleteness.FullSave, modReport?.Game, cancellationToken),
            BackupStep.AskModToSave => () => AskModThenCapture(session, plan.Kind, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(plan), $"Not expected: {plan.Step}")
        };

        executeStep();
        return true;
    }

    /// <summary>
    /// The mod's last word still describes a closed save, unless the save was written to long after it.
    /// </summary>
    private GameSnapshotInfo? DescribeClosedSave(SaveSession session, ModReport? modReport) =>
        modReport is not null
        && modReport.Identity == session.Identity
        && session.LastChangeUtc.ToUnixTimeMilliseconds() - modReport.ReportUnixMilliseconds <= _timings.ModReportMaximumAge.TotalMilliseconds
            ? modReport.Game with { FullSaveDurationMilliseconds = null }
            : null;

    private bool IsModActive(SaveIdentity identity, GameProcessInfo? game, ModReport? modReport)
    {
        if (game is null || modReport is null || modReport.Identity != identity)
        {
            return false;
        }

        if (modReport.ReportUnixMilliseconds <= _unresponsiveModReportUnixMilliseconds)
        {
            return false;
        }

        long reportAgeMilliseconds = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds() - modReport.ReportUnixMilliseconds;

        if (reportAgeMilliseconds > _timings.ModReportMaximumAge.TotalMilliseconds)
        {
            return false;
        }

        // The game can restart within that age, and then the report is from its earlier run.
        return game.StartedUtc == DateTimeOffset.MinValue
            || modReport.ReportUnixMilliseconds >= (game.StartedUtc - GAME_START_TOLERANCE).ToUnixTimeMilliseconds();
    }

    private bool IsSaveLoaded(SaveSession session, GameProcessInfo? game, bool isModActive, DateTimeOffset now)
    {
        if (game is null)
        {
            return false;
        }

        if (isModActive)
        {
            return true;
        }

        bool hasRecentActivity = now - session.LastChangeUtc <= _timings.LoadedSaveActivityWindow;

        if (!FileUsageProbe.IsSupported)
        {
            return hasRecentActivity;
        }

        if (now - session.LastUsageProbeUtc >= USAGE_PROBE_INTERVAL)
        {
            session.LastUsageProbeUtc = now;
            session.WasOpenAtLastProbe = SaveUsageInspector.IsSaveOpen(_paths.GetSaveDirectoryPath(session.Identity));
        }

        return session.WasOpenAtLastProbe;
    }

    private bool IsAnySaveLoaded(GameProcessInfo? game, ModReport? modReport)
    {
        if (game is null)
        {
            return false;
        }

        if (modReport is not null && IsModActive(modReport.Identity, game, modReport))
        {
            return true;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        // Asking about open files is slow, so only a save that was written to since the game started is asked about.
        return _sessionMap.Values.Any(session => session.LastChangeUtc >= game.StartedUtc && IsSaveLoaded(session, game, isModActive: false, now));
    }

    private void FollowUpdate(GameProcessInfo? game, ModReport? modReport)
    {
        if (_updater is null)
        {
            return;
        }

        HelperUpdateState previousState = _updater.State;
        _updater.Look(_modChannel.TryReadHelperRelease(), game, _options.UpdateAutomatically);

        if (_updater.IsReadyToInstall && !_isBackupDue && _pendingRestore is null && !IsAnySaveLoaded(game, modReport))
        {
            _updater.Install();
        }

        _hasUnwrittenAnnouncement |= _updater.State != previousState;
    }

    private void CaptureHot(SaveSession session, BackupKind kind, GameProcessInfo? game, GameSnapshotInfo? recordedGame, CancellationToken cancellationToken)
    {
        WaitForQuiet(session, cancellationToken);

        // The game writes to the save just before the mod's first report, which can come during the wait.
        if (kind != BackupKind.Manual && IsModActive(session.Identity, game, ReadModReport()))
        {
            return;
        }

        RunBackup(session, kind, SaveCompleteness.HotSave, recordedGame, cancellationToken);
    }

    private void CaptureAfterQuiet(SaveSession session, BackupKind kind, SaveCompleteness completeness, GameSnapshotInfo? game, CancellationToken cancellationToken)
    {
        WaitForQuiet(session, cancellationToken);
        RunBackup(session, kind, completeness, game, cancellationToken);
    }

    /// <summary>
    /// The game goes on while its save is copied, so the character can be bitten or dead in the copy.
    /// </summary>
    private GameSnapshotInfo? FollowCharacter(SaveIdentity identity, BackupKind kind, GameSnapshotInfo? game)
    {
        if (game is null || ReadModReport() is not ModReport laterReport || laterReport.Identity != identity)
        {
            return game;
        }

        bool isDead = laterReport.PlayerState == PlayerState.Dead;

        // A scheduled backup of a dead character would only push an older, living one out.
        if (isDead && kind == BackupKind.Scheduled)
        {
            throw new CharacterDiedException();
        }

        bool wasInfectedSince = game.Infection is null && laterReport.Game.Infection is not null;

        return isDead || wasInfectedSince
            ? game with
            {
                CharacterName = laterReport.Game.CharacterName,
                PlayerState = laterReport.Game.PlayerState,
                Infection = laterReport.Game.Infection
            }
            : game;
    }

    private void WaitForQuiet(SaveSession session, CancellationToken cancellationToken)
    {
        long waitStartedTimestamp = Stopwatch.GetTimestamp();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            DateTimeOffset? lastActivityUtc = _activityMonitor?.GetLastActivityUtc(session.Identity);

            if (lastActivityUtc > session.LastChangeUtc)
            {
                session.LastChangeUtc = lastActivityUtc.Value;
            }

            TimeSpan quietFor = _timeProvider.GetUtcNow() - session.LastChangeUtc;

            if (quietFor >= _timings.QuietBeforeCapture)
            {
                return;
            }

            if (Stopwatch.GetElapsedTime(waitStartedTimestamp) >= _timings.QuietWaitTimeout)
            {
                _log.Info($"{session.Identity} was written to without a pause for {_timings.QuietWaitTimeout.TotalSeconds:0} s. Copying anyway: the copy only keeps files that read the same twice.");
                return;
            }

            TimeSpan remainingQuiet = _timings.QuietBeforeCapture - quietFor;
            cancellationToken.WaitHandle.WaitOne(remainingQuiet < QUIET_POLL_INTERVAL ? remainingQuiet : QUIET_POLL_INTERVAL);
        }
    }

    private void AskModThenCapture(SaveSession session, BackupKind kind, CancellationToken cancellationToken)
    {
        SaveReply reply = RequestSave(cancellationToken, out ModReport? modReport, out bool hasGameExited);

        if (hasGameExited)
        {
            // The next pass backs the save up as one that is no longer loaded.
            return;
        }

        Action captureStep = reply switch
        {
            SaveReply.SavedFull => () => CaptureAfterFullSave(session, kind, modReport, cancellationToken),
            SaveReply.SavedLive => () => CaptureAfterLiveSave(session, kind, modReport, cancellationToken),
            SaveReply.SkippedDead when kind != BackupKind.Manual => () =>
                _log.Info($"The character in {session.Identity} is dead. No scheduled backup until a character is alive again."),
            SaveReply.None => () =>
            {
                _unresponsiveModReportUnixMilliseconds = Math.Max(modReport?.ReportUnixMilliseconds ?? 0, _unresponsiveModReportUnixMilliseconds);
                _log.Warning($"The companion mod did not answer within {_timings.SaveAnswerTimeout.TotalSeconds:0} s. Backups of {session.Identity} hold hot-saved data until it reports again.");
                CaptureAfterQuiet(session, kind, SaveCompleteness.HotSave, modReport?.Game, cancellationToken);
            },
            SaveReply.SkippedDead or SaveReply.SkippedOther or SaveReply.Failed => () =>
            {
                _log.Info($"The companion mod did not save the game ({modReport?.LastRequestResultText}). Copying what the game has hot-saved instead.");
                CaptureAfterQuiet(session, kind, SaveCompleteness.HotSave, modReport?.Game, cancellationToken);
            },
            _ => throw new ArgumentOutOfRangeException(nameof(reply), $"Not expected: {reply}")
        };

        captureStep();
    }

    private void CaptureAfterFullSave(SaveSession session, BackupKind kind, ModReport? modReport, CancellationToken cancellationToken)
    {
        SaveCompleteness completeness = SaveCompleteness.FullSave;

        if (!WasFullSaveWritten(session.Identity))
        {
            _log.Warning($"The companion mod reported a full save of {session.Identity}, but the game did not rewrite {string.Join(" and ", FULL_SAVE_MARKER_FILE_NAMES)}. The backup is marked as a hot save.");
            completeness = SaveCompleteness.HotSave;
        }

        if (modReport?.Game.FullSaveDurationMilliseconds is long fullSaveDurationMilliseconds)
        {
            _log.Info($"Full save of {session.Identity} in the game: it held the game still for {fullSaveDurationMilliseconds} ms.");
        }

        CaptureAfterQuiet(session, kind, completeness, modReport?.Game, cancellationToken);
    }

    private void CaptureAfterLiveSave(SaveSession session, BackupKind kind, ModReport? modReport, CancellationToken cancellationToken)
    {
        LiveSaveCost? liveSave = modReport?.LastLiveSave is LiveSaveCost cost && cost.RequestId == _requestId ? cost : null;
        SaveCompleteness completeness = SaveCompleteness.Live;

        if (liveSave is { FailedPartNames.Count: > 0 })
        {
            _log.Warning($"The live save of {session.Identity} could not write {string.Join(", ", liveSave.FailedPartNames)}. Those parts are as old as the game's last save of them.");
        }

        long backgroundSaveAskedUnixMilliseconds = liveSave?.FinishedUnixMilliseconds is long finishedUnixMilliseconds and > 0
            ? finishedUnixMilliseconds
            : _requestUnixMilliseconds;

        if (!WaitForLiveSave(session.Identity, backgroundSaveAskedUnixMilliseconds, cancellationToken, out bool isGamePaused))
        {
            if (isGamePaused)
            {
                _log.Info($"The game was paused before it had finished the live save of {session.Identity}, so the backup waits.");
                return;
            }

            _log.Warning($"The game's background save did not write {LIVE_SAVE_MARKER_FILE_NAME} of {session.Identity} within {_timings.LiveSaveProofTimeout.TotalSeconds:0} s of the live save. The backup is marked as a hot save.");
            completeness = SaveCompleteness.HotSave;
        }

        if (liveSave is not null)
        {
            _log.Info($"Live save of {session.Identity} in the game: {liveSave.PartCount} parts, one per frame, in {liveSave.DurationMilliseconds} ms; the longest part {liveSave.LongestPartName} {liveSave.LongestPartMilliseconds} ms.");
        }

        CaptureAfterQuiet(session, kind, completeness, modReport?.Game, cancellationToken);
    }

    private bool WaitForLiveSave(SaveIdentity identity, long askedUnixMilliseconds, CancellationToken cancellationToken, out bool isGamePaused)
    {
        string saveDirectoryPath = _paths.GetSaveDirectoryPath(identity);
        string markerFilePath = Path.Combine(saveDirectoryPath, LIVE_SAVE_MARKER_FILE_NAME);
        DateTime earliestWriteUtc = DateTimeOffset.FromUnixTimeMilliseconds(askedUnixMilliseconds).UtcDateTime - GetWriteTimeTolerance(saveDirectoryPath);
        long waitStartedTimestamp = Stopwatch.GetTimestamp();
        isGamePaused = false;

        while (true)
        {
            if (File.GetLastWriteTimeUtc(markerFilePath) >= earliestWriteUtc)
            {
                return true;
            }

            if (ReadModReport() is { IsGamePaused: true })
            {
                isGamePaused = true;
                return false;
            }

            if (Stopwatch.GetElapsedTime(waitStartedTimestamp) >= _timings.LiveSaveProofTimeout)
            {
                return false;
            }

            cancellationToken.WaitHandle.WaitOne(LIVE_SAVE_PROOF_POLL_INTERVAL);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static TimeSpan GetWriteTimeTolerance(string directoryPath)
    {
        try
        {
            string? rootPath = Path.GetPathRoot(Path.GetFullPath(directoryPath));
            bool isFatDrive = !string.IsNullOrEmpty(rootPath)
                && new DriveInfo(rootPath).DriveFormat.StartsWith(FAT_DRIVE_FORMAT_PREFIX, StringComparison.OrdinalIgnoreCase);
            return isFatDrive ? FULL_SAVE_MARKER_TOLERANCE : LIVE_SAVE_MARKER_TOLERANCE;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return FULL_SAVE_MARKER_TOLERANCE;
        }
    }

    private void LogLiveSaveFramesOnce(ModReport? modReport)
    {
        if (modReport?.LastLiveSave is not { HasFrames: true } liveSave
            || _firstRequestIdOfRun == 0
            || liveSave.RequestId < _firstRequestIdOfRun
            || liveSave.RequestId == _loggedLiveSaveFramesRequestId)
        {
            return;
        }

        _loggedLiveSaveFramesRequestId = liveSave.RequestId;
        _log.Info($"Frames around the live save of {modReport.Identity}: the longest {liveSave.LongestFrameDuringMilliseconds} ms, against {liveSave.LongestFrameBeforeMilliseconds} ms in the seconds before.");
    }

    private SaveReply RequestSave(CancellationToken cancellationToken, out ModReport? modReport, out bool hasGameExited)
    {
        long nowUnixMilliseconds = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

        // Taken from the clock, so ids keep rising across restarts of the watcher.
        _requestId = Math.Max(nowUnixMilliseconds, _requestId + 1);
        _requestUnixMilliseconds = nowUnixMilliseconds;
        if (_firstRequestIdOfRun == 0)
        {
            _firstRequestIdOfRun = _requestId;
        }
        WriteAnnouncement();

        long requestStartedTimestamp = Stopwatch.GetTimestamp();
        long lastGameCheckTimestamp = requestStartedTimestamp;
        WaitHandle[] waitHandles = [_modSignal, cancellationToken.WaitHandle];
        modReport = null;
        hasGameExited = false;

        while (Stopwatch.GetElapsedTime(requestStartedTimestamp) < _timings.SaveAnswerTimeout)
        {
            WaitHandle.WaitAny(waitHandles, MOD_REPLY_POLL_INTERVAL);
            cancellationToken.ThrowIfCancellationRequested();

            modReport = ReadModReport();

            if (modReport is not null && modReport.LastRequestId == _requestId)
            {
                return modReport.LastRequestReply;
            }

            // A player who leaves makes the game save on its own, and nobody in the main menu answers the request.
            if (modReport?.LastFullSaveUnixMilliseconds >= _requestUnixMilliseconds)
            {
                return SaveReply.SavedFull;
            }

            if (Stopwatch.GetElapsedTime(lastGameCheckTimestamp) >= GAME_EXIT_CHECK_INTERVAL)
            {
                lastGameCheckTimestamp = Stopwatch.GetTimestamp();

                if (GameProcessProbe.Find(_options.GameProcessName) is null)
                {
                    hasGameExited = true;
                    return SaveReply.None;
                }
            }
        }

        return SaveReply.None;
    }

    private ModReport? ReadModReport()
    {
        ModReport? modReport = _modChannel.TryReadReport();

        if (modReport is null)
        {
            return null;
        }

        SaveIdentity knownIdentity = ResolveKnownIdentity(modReport.Identity);

        return knownIdentity == modReport.Identity ? modReport : modReport with { Identity = knownIdentity };
    }

    private SaveIdentity ResolveKnownIdentity(SaveIdentity namedIdentity)
    {
        if (_sessionMap.ContainsKey(namedIdentity))
        {
            return namedIdentity;
        }

        // After an update the game can spell a mode unlike its folder, so a name that only one save has is enough.
        SaveIdentity? matchingIdentity = null;

        foreach (SaveIdentity knownIdentity in _sessionMap.Keys)
        {
            if (!string.Equals(knownIdentity.SaveName, namedIdentity.SaveName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (matchingIdentity is not null)
            {
                return namedIdentity;
            }

            matchingIdentity = knownIdentity;
        }

        return matchingIdentity ?? namedIdentity;
    }

    private void TakeModCommand(GameProcessInfo? game, CancellationToken cancellationToken)
    {
        if (game is null || _modChannel.TryReadCommand() is not ModCommand command || command.CommandId <= _commandId)
        {
            return;
        }

        // Only the newest thing the player asked for counts.
        DiscardPendingRestore();
        _commandId = command.CommandId;
        _backupCommandSession = null;

        if (command.IsHandledByMod)
        {
            // The player was told that nothing was changed, so changing the save now would go behind their back.
            _log.Info($"The game gave up on a command for {command.Identity} before the watcher could take it ({command.Kind}). It is not carried out.");
            AnswerCommand(ModCommandState.Failed, COMMAND_WITHDRAWN_TEXT);
            return;
        }

        if (_timeProvider.GetUtcNow().ToUnixTimeMilliseconds() - command.CommandId > _timings.ModCommandMaximumAge.TotalMilliseconds)
        {
            AnswerCommand(ModCommandState.Failed, COMMAND_TOO_OLD_TEXT);
            return;
        }

        Action startCommand = command.Kind switch
        {
            ModCommandKind.BackupNow => () => StartBackupCommand(command),
            ModCommandKind.Restore => () => StartRestoreCommand(command, cancellationToken),
            ModCommandKind.OpenFolder => () => ShowBackupFolder(command),
            ModCommandKind.DeleteBackups => () => DeleteBackupsOfGoneSave(command.Identity),
            _ => throw new ArgumentOutOfRangeException(nameof(command), $"Not expected: {command.Kind}")
        };

        startCommand();
    }

    /// <summary>
    /// A save that is gone is in no session, and must not be taken for another one of the same name.
    /// </summary>
    private SaveIdentity ResolveBackedUpIdentity(SaveIdentity namedIdentity) =>
        _repository.ListBackups(namedIdentity).Count > 0 ? namedIdentity : ResolveKnownIdentity(namedIdentity);

    private void DeleteBackupsOfGoneSave(SaveIdentity identity)
    {
        // Answered first, since many files take a few seconds.
        AnswerCommand(ModCommandState.Working, string.Empty);
        _isBackupListStale = true;
        string failureText;

        try
        {
            failureText = DescribeFailure(_goneSaveBackups.MoveToRecycleBin(identity));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
        {
            _log.Error($"The backups of {identity} could not be deleted.", exception);
            failureText = $"Not deleted: {exception.Message}";
        }

        AnswerCommand(failureText.Length == 0 ? ModCommandState.Done : ModCommandState.Failed, failureText);
    }

    private static string DescribeFailure(BackupRemoval removal) => removal switch
    {
        BackupRemoval.Done => string.Empty,
        BackupRemoval.Partial => BACKUPS_PARTLY_DELETED_TEXT,
        BackupRemoval.Refused => BACKUPS_NOT_RECYCLED_TEXT,
        BackupRemoval.SaveExists => SAVE_STILL_THERE_TEXT,
        BackupRemoval.NoBackups => BACKUPS_GONE_TEXT,
        _ => throw new ArgumentOutOfRangeException(nameof(removal), $"Not expected: {removal}")
    };

    private void ShowBackupFolder(ModCommand command)
    {
        SaveIdentity identity = ResolveBackedUpIdentity(command.Identity);
        BackupDescriptor? backup = command.BackupFileName.Length == 0
            ? null
            : _repository.ListBackups(identity).Find(candidate => string.Equals(candidate.FileName, command.BackupFileName, StringComparison.OrdinalIgnoreCase));
        string saveBackupDirectoryPath = _paths.GetBackupDirectoryPath(identity);

        try
        {
            if (backup is not null)
            {
                _fileExplorer.ShowFile(backup.FilePath);
            }
            else
            {
                string directoryPath = Directory.Exists(saveBackupDirectoryPath) ? saveBackupDirectoryPath : _paths.BackupRootPath;
                Directory.CreateDirectory(directoryPath);
                _fileExplorer.ShowDirectory(directoryPath);
            }
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException)
        {
            _log.Warning($"File Explorer could not be opened on the backups of {identity}: {exception.Message}");
            AnswerCommand(ModCommandState.Failed, FOLDER_NOT_SHOWN_TEXT);
            return;
        }

        _log.Info($"The backups of {identity} were shown in File Explorer, as asked in the game.");
        AnswerCommand(ModCommandState.Done, string.Empty);
    }

    private void StartBackupCommand(ModCommand command)
    {
        SaveIdentity identity = ResolveKnownIdentity(command.Identity);

        if (!_sessionMap.TryGetValue(identity, out SaveSession? session) || !Directory.Exists(_paths.GetSaveDirectoryPath(identity)))
        {
            AnswerCommand(ModCommandState.Failed, UNKNOWN_SAVE_TEXT);
            return;
        }

        session.HasManualRequest = true;
        _backupCommandSession = session;
        _log.Info($"Backup of {identity} requested in the game.");
        AnswerCommand(ModCommandState.Working, string.Empty);
    }

    private void StartRestoreCommand(ModCommand command, CancellationToken cancellationToken)
    {
        SaveIdentity identity = ResolveBackedUpIdentity(command.Identity);
        BackupDescriptor? backup = _repository.ListBackups(identity)
            .Find(candidate => string.Equals(candidate.FileName, command.BackupFileName, StringComparison.OrdinalIgnoreCase));

        if (backup is null)
        {
            _isBackupListStale = true;
            AnswerCommand(ModCommandState.Failed, BACKUP_GONE_TEXT);
            return;
        }

        _log.Info($"Restore of {identity} from {backup.FileName} requested in the game.");

        // Set before the answer, so the progress that the game shows starts at zero.
        _announcementWriter.SetCommandProgress(0);
        AnswerCommand(ModCommandState.Working, string.Empty);

        if (TryStage(backup, cancellationToken, out string failureText) is not StagedRestore stagedRestore)
        {
            AnswerCommand(ModCommandState.Failed, failureText);
            return;
        }

        if (IsCommandWithdrawn(command.CommandId))
        {
            _log.Info($"The game gave up on the restore of {identity} from {backup.FileName} while the backup was unpacked. It is not put in place.");
            _restorer.Discard(stagedRestore);
            AnswerCommand(ModCommandState.Failed, COMMAND_WITHDRAWN_TEXT);
            return;
        }

        _pendingRestore = new PendingRestore(stagedRestore, command.CommandId, _timeProvider.GetUtcNow() + _timings.RestoreWaitTimeout, Stopwatch.GetTimestamp());
        AnswerCommand(ModCommandState.Ready, string.Empty);
    }

    private StagedRestore? TryStage(BackupDescriptor backup, CancellationToken cancellationToken, out string failureText)
    {
        failureText = string.Empty;

        try
        {
            return _restorer.Stage(backup, percent => _announcementWriter.SetCommandProgress(percent), cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            _log.Error($"{backup.FileName} was not restored.", exception);
            failureText = BACKUP_DAMAGED_TEXT;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
        {
            _log.Error($"{backup.FileName} could not be unpacked for a restore.", exception);
            failureText = $"The backup could not be unpacked: {exception.Message}";
            return null;
        }
        finally
        {
            _announcementWriter.SetCommandProgress(null);
        }
    }

    private void PutPendingRestoreInPlace(ModReport? modReport, CancellationToken cancellationToken)
    {
        if (_pendingRestore is not PendingRestore pendingRestore)
        {
            return;
        }

        StagedRestore stagedRestore = pendingRestore.StagedRestore;
        SaveIdentity identity = stagedRestore.Backup.Identity;
        SaveSession session = GetOrAddSession(identity);
        GameSnapshotInfo? closedSave = DescribeClosedSave(session, modReport);
        long swapStartedTimestamp = Stopwatch.GetTimestamp();
        bool isPutInPlace;

        try
        {
            isPutInPlace = _restorer.TryPutInPlace(stagedRestore, closedSave, () => IsRestoreStillWanted(pendingRestore), cancellationToken);
        }
        catch (SaveInUseException)
        {
            // The game still has the save open, so the next look tries again until the deadline.
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException or InvalidDataException)
        {
            _log.Error($"The restore of {identity} from {stagedRestore.Backup.FileName} failed.", exception);
            DiscardPendingRestore();
            AnswerCommand(ModCommandState.Failed, $"Not restored: {exception.Message}");
            return;
        }

        if (!isPutInPlace)
        {
            DropPendingRestore(pendingRestore);
            return;
        }

        _pendingRestore = null;

        // Answered at once, so the game can load the save while the replaced one is still being packed.
        AnswerCommand(ModCommandState.Done, string.Empty);
        LogGoBackDurations(pendingRestore, Stopwatch.GetElapsedTime(swapStartedTimestamp));

        long keepStartedTimestamp = Stopwatch.GetTimestamp();

        try
        {
            _restorer.KeepReplacedSave(stagedRestore, closedSave, cancellationToken);

            if (!stagedRestore.RewritesInPlace)
            {
                _log.Info(string.Create(CultureInfo.InvariantCulture, $"Packing the save that the go-back replaced took {(long)Stopwatch.GetElapsedTime(keepStartedTimestamp).TotalMilliseconds} ms."));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException)
        {
            _log.Error($"The save that the restore replaced could not be packed into a safety backup. It is kept in {stagedRestore.StagingDirectoryPath}.", exception);
            RememberError($"The save a restore replaced is kept unpacked in {stagedRestore.StagingDirectoryPath}: {exception.Message}");
        }

        // The restore's own writes reach the watcher a moment later and must not count as play.
        session.LastBackupUtc = _timeProvider.GetUtcNow() + _timings.RestoreSettleTime;
        _lastDeletedGameCheckUtc = DateTimeOffset.MinValue;
        _isBackupListStale = true;
    }

    private void LogGoBackDurations(PendingRestore pendingRestore, TimeSpan swapDuration)
    {
        StagedRestore stagedRestore = pendingRestore.StagedRestore;
        TimeSpan gameWait = Stopwatch.GetElapsedTime(pendingRestore.ReadyTimestamp) - swapDuration;

        if (stagedRestore.RewritesInPlace)
        {
            _log.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"Went back to {stagedRestore.Backup.FileName}: opening it took {(long)stagedRestore.OpenDuration.TotalMilliseconds} ms, comparing it with the save and unpacking the {stagedRestore.UnpackedFileCount} files that differed {(long)stagedRestore.UnpackDuration.TotalMilliseconds} ms, waiting for the game to let go of the save {(long)gameWait.TotalMilliseconds} ms, and putting it in place {(long)swapDuration.TotalMilliseconds} ms: "
                + $"the safety backup {(long)stagedRestore.SafetyBackupDuration.TotalMilliseconds} ms, then rewriting the save {(long)stagedRestore.RewriteDuration.TotalMilliseconds} ms ({stagedRestore.WrittenFileCount} files written, {stagedRestore.RemovedFileCount} removed, {stagedRestore.KeptFileCount} kept as they were)."));
            return;
        }

        _log.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"Went back to {stagedRestore.Backup.FileName}: opening it took {(long)stagedRestore.OpenDuration.TotalMilliseconds} ms, unpacking and checking {(long)stagedRestore.UnpackDuration.TotalMilliseconds} ms, waiting for the game to let go of the save {(long)gameWait.TotalMilliseconds} ms, and the swap {(long)swapDuration.TotalMilliseconds} ms."));
    }

    private bool IsRestoreStillWanted(PendingRestore pendingRestore) =>
        _timeProvider.GetUtcNow() < pendingRestore.DeadlineUtc && !IsCommandWithdrawn(pendingRestore.CommandId);

    private void DropPendingRestore(PendingRestore pendingRestore)
    {
        string backupFileName = pendingRestore.StagedRestore.Backup.FileName;
        SaveIdentity identity = pendingRestore.StagedRestore.Backup.Identity;
        bool isTimeUp = _timeProvider.GetUtcNow() >= pendingRestore.DeadlineUtc;

        if (isTimeUp)
        {
            _log.Warning($"The game did not let go of {identity} within {_timings.RestoreWaitTimeout.TotalSeconds:0} s. The restore from {backupFileName} was given up.");
        }
        else
        {
            _log.Info($"The game gave up on the restore of {identity} from {backupFileName} before the save was swapped. It is not put in place.");
        }

        DiscardPendingRestore();
        AnswerCommand(ModCommandState.Failed, isTimeUp ? SAVE_NOT_RELEASED_TEXT : COMMAND_WITHDRAWN_TEXT);
    }

    private bool IsCommandWithdrawn(long commandId) =>
        _modChannel.TryReadCommand() is ModCommand command
        && (command.CommandId > commandId || (command.CommandId == commandId && command.IsHandledByMod));

    /// <summary>
    /// The game is not told, so the caller must answer the command unless a newer one took its place.
    /// </summary>
    private void DiscardPendingRestore()
    {
        if (_pendingRestore is not PendingRestore pendingRestore)
        {
            return;
        }

        _pendingRestore = null;
        _restorer.Discard(pendingRestore.StagedRestore);
    }

    private void GiveUpPendingRestore()
    {
        if (_pendingRestore is null)
        {
            return;
        }

        DiscardPendingRestore();
        AnswerCommand(ModCommandState.Failed, WATCHER_RESTARTED_TEXT);
    }

    private void AnswerCommand(ModCommandState state, string text)
    {
        _commandState = state;
        _commandText = text;
        WriteAnnouncement();
    }

    private void AnswerBackupCommand(SaveSession session, string? failureText)
    {
        if (!ReferenceEquals(session, _backupCommandSession))
        {
            return;
        }

        _backupCommandSession = null;
        AnswerCommand(failureText is null ? ModCommandState.Done : ModCommandState.Failed, failureText ?? string.Empty);
    }

    private void LookAfterGoneSaves()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        foreach (SaveIdentity identity in _modChannel.TakeDeletedSaves())
        {
            try
            {
                _isBackupListStale |= _goneSaveBackups.NoteDeletedInGame(identity);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _log.Warning($"{identity} was deleted in the game, which could not be noted, so its backups stay: {exception.Message}");
            }
        }

        if (now - _lastDeletedGameCheckUtc >= _timings.DeletedGameCheckInterval)
        {
            _lastDeletedGameCheckUtc = now;
            _isBackupListStale |= _goneSaveBackups.LookAfter();
        }
    }

    private void PublishBackupList(GameProcessInfo? game)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (game is not null && now - _lastBackupListCheckUtc >= _timings.BackupListRefreshInterval)
        {
            _isBackupListStale = true;
        }

        if (!_isBackupListStale || !Directory.Exists(_modChannel.DirectoryPath))
        {
            return;
        }

        _lastBackupListCheckUtc = now;

        try
        {
            List<BackupListing> listings = _pictureStore.Synchronize(BackupListMessage.SelectListed(_backupCatalog.List(_repository, _timeProvider.LocalTimeZone)));
            _goneSaveBackups.Describe(listings);

            if (listings.SequenceEqual(_publishedBackupListings) && _modChannel.HasBackupList())
            {
                _isBackupListStale = false;
                return;
            }

            long revision = Math.Max(now.ToUnixTimeMilliseconds(), _backupListRevision + 1);

            if (_modChannel.TryWriteBackupList(revision, listings, _timeProvider.LocalTimeZone))
            {
                _backupListRevision = revision;
                _publishedBackupListings = listings;
                _isBackupListStale = false;
                WriteAnnouncement();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left stale, the list would be tried again on every pass, and the next refresh looks anyway.
            _isBackupListStale = false;
        }
    }

    /// <summary>
    /// The game logs a failed save and carries on, so the mod's answer alone does not prove it.
    /// </summary>
    private bool WasFullSaveWritten(SaveIdentity identity)
    {
        DateTime earliestWriteUtc = DateTimeOffset.FromUnixTimeMilliseconds(_requestUnixMilliseconds).UtcDateTime - FULL_SAVE_MARKER_TOLERANCE;
        string saveDirectoryPath = _paths.GetSaveDirectoryPath(identity);

        foreach (string markerFileName in FULL_SAVE_MARKER_FILE_NAMES)
        {
            if (File.GetLastWriteTimeUtc(Path.Combine(saveDirectoryPath, markerFileName)) < earliestWriteUtc)
            {
                return false;
            }
        }

        return true;
    }

    private void RunBackup(SaveSession session, BackupKind kind, SaveCompleteness completeness, GameSnapshotInfo? game, CancellationToken cancellationToken)
    {
        DateTimeOffset captureStartedUtc = _timeProvider.GetUtcNow();

        // The mod keeps reporting how long the last full save took, which belongs only to the backup after it.
        GameSnapshotInfo? recordedGame = completeness == SaveCompleteness.FullSave || game is null
            ? game
            : game with { FullSaveDurationMilliseconds = null };

        try
        {
            BackupDescriptor backup = _repository.CreateBackup(
                session.Identity,
                kind,
                completeness,
                recordedGame,
                cancellationToken,
                gameBefore => FollowCharacter(session.Identity, kind, gameBefore));

            session.LastBackupUtc = captureStartedUtc;

            session.ConsecutiveFailureCount = 0;
            session.LastFailureUtc = null;
            session.HasManualRequest = false;

            _status = _status with
            {
                LastBackupSave = session.Identity.ToString(),
                LastBackupFile = backup.FileName,
                LastBackupUtc = captureStartedUtc,
                LastBackupBytes = backup.SizeBytes,
                LastFullSaveDurationMilliseconds = recordedGame?.FullSaveDurationMilliseconds ?? _status.LastFullSaveDurationMilliseconds,
                BackupsMadeCount = _status.BackupsMadeCount + 1
            };
            _isStatusDirty = true;
            _isBackupListStale = true;

            string localTime = TimeZoneInfo.ConvertTime(captureStartedUtc, _timeProvider.LocalTimeZone).ToString(NOTICE_TIME_FORMAT, CultureInfo.InvariantCulture);
            string completenessText = completeness switch
            {
                SaveCompleteness.FullSave => "full save",
                SaveCompleteness.Live => "live save",
                SaveCompleteness.HotSave => "hot save only",
                SaveCompleteness.Closed => "game closed",
                _ => throw new ArgumentOutOfRangeException(nameof(completeness), $"Not expected: {completeness}")
            };
            AnswerBackupCommand(session, failureText: null);
            ShowNotice($"Better Saves: backup {localTime} ({completenessText})", ModNoticeKind.Backup);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (CharacterDiedException)
        {
            _log.Info($"The character in {session.Identity} died while a backup of it was made, so that backup is dropped. No scheduled backup until a character is alive again.");
        }
        catch (Exception) when (!Directory.Exists(_paths.GetSaveDirectoryPath(session.Identity)))
        {
            session.HasManualRequest = false;
            _log.Info($"{session.Identity} is gone, so no backup of it was made.");
            AnswerBackupCommand(session, SAVE_GONE_TEXT);
        }
        catch (Exception exception)
        {
            // Whatever is wrong with one save, the others must still be backed up.
            session.ConsecutiveFailureCount++;
            session.LastFailureUtc = _timeProvider.GetUtcNow();
            session.HasManualRequest = false;

            _log.Error($"The backup of {session.Identity} failed (attempt {session.ConsecutiveFailureCount} in a row).", exception);
            _status = _status with { BackupsFailedCount = _status.BackupsFailedCount + 1 };
            RememberError($"Backup of {session.Identity} failed: {exception.Message}");
            AnswerBackupCommand(session, $"The backup failed: {exception.Message}");

            if (exception is not CaptureUnstableException || session.ConsecutiveFailureCount > 1)
            {
                ShowNotice("Better Saves: BACKUP FAILED. See the watcher log.", ModNoticeKind.Warning);
            }
        }
    }

    private void RememberError(string message)
    {
        _status = _status with { LastError = message, LastErrorUtc = _timeProvider.GetUtcNow() };
        _isStatusDirty = true;
    }

    private void GreetMod(GameProcessInfo? game, ModReport? modReport)
    {
        if (modReport is null || modReport.SessionId == _greetedModSessionId || !IsModActive(modReport.Identity, game, modReport))
        {
            return;
        }

        _greetedModSessionId = modReport.SessionId;
        _isStatusDirty = true;
        _log.Info($"Companion mod {modReport.ModVersion} reports {modReport.Identity} loaded (game {modReport.Game.GameVersion}).");
        ShowNotice($"Better Saves on: backup every {IntervalText.Describe(BackupInterval)}, keeping {_options.MaxBackupCount}.", ModNoticeKind.Info);
    }

    private void ShowNotice(string text, ModNoticeKind kind)
    {
        _noticeId = Math.Max(_timeProvider.GetUtcNow().ToUnixTimeMilliseconds(), _noticeId + 1);
        _noticeText = text;
        _noticeKind = kind;
        WriteAnnouncement();
    }

    private void SayGoodbye()
    {
        // The game goes on to say that the update is being installed, which starts the helper again.
        if (_updater is not { State: HelperUpdateState.Installing })
        {
            _hasStopped = true;
            AnnounceToGame();
        }
    }

    private void AnnounceToGame()
    {
        // Only the game makes its Lua folder.
        if (Directory.Exists(_modChannel.DirectoryPath))
        {
            WriteAnnouncement();
        }
    }

    private void WriteHeartbeatIfDue(GameProcessInfo? game)
    {
        if (_hasUnwrittenAnnouncement || (game is not null && _timeProvider.GetUtcNow() - _lastHeartbeatUtc >= _timings.HeartbeatInterval))
        {
            WriteAnnouncement();
        }
    }

    private void WriteAnnouncement()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        bool wasWritten = _announcementWriter.TryWrite(_modChannel, new WatcherAnnouncement
        {
            WatcherVersion = ToolVersion.Text,
            HeartbeatUnixMilliseconds = now.ToUnixTimeMilliseconds(),
            IsStopped = _hasStopped,
            Settings = _options,
            StartsWithWindows = _startupSwitch?.IsOn,
            RequestId = _requestId,
            RequestUnixMilliseconds = _requestUnixMilliseconds,
            NoticeId = _noticeId,
            NoticeKind = _noticeKind,
            NoticeText = _noticeText,
            BackupListRevision = _backupListRevision,
            CommandId = _commandId,
            CommandState = _commandState,
            CommandText = _commandText,
            CommandDeadlineUnixMilliseconds = _pendingRestore?.DeadlineUtc.ToUnixTimeMilliseconds() ?? 0,
            UpdateState = _updater?.State ?? HelperUpdateState.None
        });

        _hasUnwrittenAnnouncement = !wasWritten;

        if (wasWritten)
        {
            _lastHeartbeatUtc = now;
        }
    }

    private void PublishStatus(GameProcessInfo? game, ModReport? modReport)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool isModActive = modReport is not null && IsModActive(modReport.Identity, game, modReport);
        bool isGameRunning = game is not null;

        if (_status.IsGameRunning != isGameRunning || _status.IsModActive != isModActive)
        {
            _isStatusDirty = true;
        }

        if (!_isStatusDirty && now - _lastStatusUtc < STATUS_REFRESH_INTERVAL)
        {
            return;
        }

        _status = _status with
        {
            WatcherProcessId = Environment.ProcessId,
            WatcherVersion = ToolVersion.Text,
            WatcherStartedUtc = _startedUtc,
            UpdatedUtc = now,
            IsGameRunning = isGameRunning,
            IsModActive = isModActive,
            ModSave = isModActive ? modReport?.Identity.ToString() : null,
            ModVersion = modReport?.ModVersion,
            BackupIntervalSeconds = (int)Math.Clamp(Math.Round(BackupInterval.TotalSeconds), 1, int.MaxValue),
            MaxBackupCount = _options.MaxBackupCount
        };

        if (WatcherStatusStore.TryWrite(_paths.StatusFilePath, _status))
        {
            _lastStatusUtc = now;
            _isStatusDirty = false;
        }
    }

    /// <summary>
    /// Nothing may be put in place after the deadline, since the mod soon tells the player that nothing was changed.
    /// </summary>
    private sealed record PendingRestore(StagedRestore StagedRestore, long CommandId, DateTimeOffset DeadlineUtc, long ReadyTimestamp);

    private sealed class CharacterDiedException() : Exception("The character died while its save was copied.");

    private sealed class SaveSession(SaveIdentity identity)
    {
        public SaveIdentity Identity { get; } = identity;

        public DateTimeOffset LastChangeUtc { get; set; } = DateTimeOffset.MinValue;

        /// <summary>
        /// The start of the newest backup's copy, since what the game writes during the copy counts as a new change.
        /// </summary>
        public DateTimeOffset? LastBackupUtc { get; set; }

        public DateTimeOffset? LastFailureUtc { get; set; }

        public int ConsecutiveFailureCount { get; set; }

        public bool HasManualRequest { get; set; }

        public DateTimeOffset? WithoutModSinceUtc { get; set; }

        public DateTimeOffset LastUsageProbeUtc { get; set; } = DateTimeOffset.MinValue;

        public bool WasOpenAtLastProbe { get; set; }
    }
}
