namespace BetterSaves.Configuration;

/// <summary>
/// The watcher's waits and timeouts, which are not user settings, so only tests shorten them.
/// </summary>
public sealed record WatcherTimings
{
    /// <summary>
    /// How long a loaded save must go without writes before a copy starts.
    /// </summary>
    public TimeSpan QuietBeforeCapture { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// How long to wait for a quiet save before copying anyway, as the copy still refuses files that change while read.
    /// </summary>
    public TimeSpan QuietWaitTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a save the game no longer has loaded must go without writes.
    /// </summary>
    public TimeSpan ClosedSaveQuiet { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long the mod gets to answer one request to save the game.
    /// </summary>
    public TimeSpan SaveAnswerTimeout { get; init; } = TimeSpan.FromSeconds(45);

    /// <summary>
    /// How long to wait after a live save for the game's background save to write the clock, which proves the map is on disk.
    /// </summary>
    public TimeSpan LiveSaveProofTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How old the mod's report may be before the mod counts as gone, as it rewrites it every five seconds while a save is loaded.
    /// </summary>
    public TimeSpan ModReportMaximumAge { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long the game must have been writing to a loaded save without a word from the mod before the save is copied anyway, since the mod is silent until the player is in the game.
    /// </summary>
    public TimeSpan ModStartTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The shortest time between two backups that follow full saves the game made on its own, unless the backup interval is shorter.
    /// </summary>
    public TimeSpan MinimumBackupSpacing { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How often the watcher looks at the world while the game runs or work is pending.
    /// </summary>
    public TimeSpan ActiveTick { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How often the watcher looks at the world while nothing is going on.
    /// </summary>
    public TimeSpan IdleTick { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The shortest time between two looks, so a burst of file events does not spin the loop.
    /// </summary>
    public TimeSpan MinimumTickSpacing { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// How often the watcher tells the mod that it is alive.
    /// </summary>
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long one look at the world may run before the watcher tells the mod that it is busy.
    /// </summary>
    public TimeSpan BusyHeartbeatDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often the watcher renews its heartbeat while it is busy.
    /// </summary>
    public TimeSpan BusyHeartbeatInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The wait after the first failed backup, which doubles with every further failure.
    /// </summary>
    public TimeSpan FailureBackoffBase { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The longest wait after repeated failures.
    /// </summary>
    public TimeSpan FailureBackoffMaximum { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a save may go without writes before it counts as no longer loaded, where open files cannot be asked for.
    /// </summary>
    public TimeSpan LoadedSaveActivityWindow { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How old a command from the game may be before it is refused, as the player has long stopped waiting for it.
    /// </summary>
    public TimeSpan ModCommandMaximumAge { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a backup restored from inside the game waits, unpacked, for the game to let go of the save.
    /// </summary>
    public TimeSpan RestoreWaitTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// How often a restore from inside the game tries to put the backup in place while it waits.
    /// </summary>
    public TimeSpan RestoreRetryInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// How long after a restore the save's writes count as the restore's own, less than the game needs to load a save.
    /// </summary>
    public TimeSpan RestoreSettleTime { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the watcher waits before it tries once more to bring back a save that a restore, cut off halfway, has left out of its folder.
    /// </summary>
    public TimeSpan StrandedSaveRetryInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How often the watcher looks for backups that someone else added or removed, such as the command line tool.
    /// </summary>
    public TimeSpan BackupListRefreshInterval { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long the backups of a game are kept after the player deleted it in the game.
    /// </summary>
    public TimeSpan DeletedGameBackupLifetime { get; init; } = TimeSpan.FromDays(30);

    /// <summary>
    /// How often the watcher looks after the backups of deleted games.
    /// </summary>
    public TimeSpan DeletedGameCheckInterval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long the installer of a newer helper may take to arrive.
    /// </summary>
    public TimeSpan InstallerFetchTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The wait before an update is tried again while Windows is busy with another installation.
    /// </summary>
    public TimeSpan OtherInstallationPause { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Replaces the user's backup interval, for tests only.
    /// </summary>
    public TimeSpan? BackupIntervalOverride { get; init; }
}
