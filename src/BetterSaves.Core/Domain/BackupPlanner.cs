using BetterSaves.Configuration;

namespace BetterSaves.Domain;

/// <summary>
/// What the watcher should do next for one save.
/// </summary>
public enum BackupStep
{
    /// <summary>
    /// Nothing yet.
    /// </summary>
    Wait,

    /// <summary>
    /// Ask the mod to save the game without stopping it, then copy.
    /// </summary>
    AskModToSave,

    /// <summary>
    /// Copy what the game has written as it runs, without asking the mod.
    /// </summary>
    CaptureHot,

    /// <summary>
    /// Copy right after a full save the game made on its own.
    /// </summary>
    CaptureAfterGameSave,

    /// <summary>
    /// Copy a save the game no longer has loaded.
    /// </summary>
    CaptureClosed
}

/// <summary>
/// Whether the player character can be saved, as the mod reports it.
/// </summary>
public enum PlayerState
{
    /// <summary>
    /// The mod has not said, or there is no character yet.
    /// </summary>
    Unknown,

    /// <summary>
    /// The character is alive.
    /// </summary>
    Alive,

    /// <summary>
    /// The character is dead, so a backup now would only hold the death.
    /// </summary>
    Dead
}

/// <summary>
/// The facts about one save at one moment, from which the next step follows.
/// </summary>
public sealed record SaveSituation
{
    /// <summary>
    /// Whether the save was written to after the newest backup started.
    /// </summary>
    public required bool HasUnsavedChanges { get; init; }

    /// <summary>
    /// The time since the newest backup started, or <see langword="null"/> when the save has no backup.
    /// </summary>
    public required TimeSpan? TimeSinceLastBackup { get; init; }

    /// <summary>
    /// The time since the game last wrote to the save.
    /// </summary>
    public required TimeSpan QuietFor { get; init; }

    /// <summary>
    /// Whether the game currently has the save loaded.
    /// </summary>
    public required bool IsSaveLoaded { get; init; }

    /// <summary>
    /// Whether the mod is answering for this save.
    /// </summary>
    public required bool IsModActive { get; init; }

    /// <summary>
    /// How long the game has been writing to the loaded save without a word from the mod, or <see langword="null"/> when the mod reports.
    /// </summary>
    public required TimeSpan? WrittenWithoutModFor { get; init; }

    /// <summary>
    /// The state of the player character, as the mod last reported it.
    /// </summary>
    public required PlayerState PlayerState { get; init; }

    /// <summary>
    /// Whether the user asked for a backup now.
    /// </summary>
    public required bool HasManualRequest { get; init; }

    /// <summary>
    /// Whether the game made a full save on its own that no backup holds yet.
    /// </summary>
    public required bool HasUnbackedGameSave { get; init; }

    /// <summary>
    /// Whether the mod says the moment suits a full save, such as a pause or a sleep.
    /// </summary>
    public required bool IsFullSaveWelcome { get; init; }

    public required bool IsGamePaused { get; init; }

    /// <summary>
    /// How many backups in a row have failed.
    /// </summary>
    public required int ConsecutiveFailureCount { get; init; }

    /// <summary>
    /// The time since the last failed backup, or <see langword="null"/> when none failed.
    /// </summary>
    public required TimeSpan? TimeSinceLastFailure { get; init; }
}

/// <summary>
/// The next step for one save and the kind of backup it leads to, unused for a wait.
/// </summary>
public readonly record struct BackupPlan(BackupStep Step, BackupKind Kind)
{
    public static BackupPlan Wait { get; } = new(BackupStep.Wait, BackupKind.Scheduled);
}

/// <summary>
/// Turns the facts about a save into its next step, with no state and no side effects.
/// </summary>
public static class BackupPlanner
{
    private const int BACKOFF_DOUBLING_LIMIT = 16;

    public static BackupPlan Plan(SaveSituation situation, TimeSpan backupInterval, WatcherTimings timings)
    {
        // A paused game writes nothing, yet a moment for its full save is reason enough for a backup when the mod can make it.
        bool isFullSaveOffered = situation.IsFullSaveWelcome && situation.IsModActive;

        if (!situation.HasUnsavedChanges && !situation.HasManualRequest && !isFullSaveOffered)
        {
            return BackupPlan.Wait;
        }

        if (IsBackingOff(situation, timings))
        {
            return BackupPlan.Wait;
        }

        BackupKind requestedKind = situation.HasManualRequest ? BackupKind.Manual : BackupKind.Scheduled;

        if (!situation.IsSaveLoaded)
        {
            return situation.QuietFor >= timings.ClosedSaveQuiet
                ? new BackupPlan(BackupStep.CaptureClosed, situation.HasManualRequest ? BackupKind.Manual : BackupKind.SessionEnd)
                : BackupPlan.Wait;
        }

        bool canAskMod = situation.IsModActive && situation.PlayerState != PlayerState.Dead;

        if (situation.HasManualRequest)
        {
            return new BackupPlan(canAskMod ? BackupStep.AskModToSave : BackupStep.CaptureHot, requestedKind);
        }

        bool isDue = situation.TimeSinceLastBackup is not TimeSpan sinceBackup || sinceBackup >= backupInterval;
        bool isSpacedFromLastBackup = isDue || situation.TimeSinceLastBackup >= timings.MinimumBackupSpacing;

        // The game also saves when the player leaves, and then nobody would answer a request to the mod.
        if (situation.HasUnbackedGameSave && isSpacedFromLastBackup)
        {
            return new BackupPlan(BackupStep.CaptureAfterGameSave, BackupKind.GameSave);
        }

        // The stop for a full save goes unnoticed in a pause or a sleep, so the backup is made then instead of at its time.
        bool isFullSaveMoment = situation.IsFullSaveWelcome && canAskMod && isSpacedFromLastBackup;

        if (!isDue && !isFullSaveMoment)
        {
            return BackupPlan.Wait;
        }

        if (!situation.IsModActive)
        {
            // Until the mod's first report the game may still be loading the save, or making it.
            return situation.WrittenWithoutModFor < timings.ModStartTimeout
                ? BackupPlan.Wait
                : new BackupPlan(BackupStep.CaptureHot, requestedKind);
        }

        // A paused game never finishes a live save, so without a full save the backup waits until the game goes on.
        if (situation.IsGamePaused && !situation.IsFullSaveWelcome)
        {
            return BackupPlan.Wait;
        }

        // A scheduled backup of a dead character would only push an older, living one out.
        return situation.PlayerState == PlayerState.Dead
            ? BackupPlan.Wait
            : new BackupPlan(BackupStep.AskModToSave, requestedKind);
    }

    private static bool IsBackingOff(SaveSituation situation, WatcherTimings timings)
    {
        if (situation.ConsecutiveFailureCount <= 0 || situation.TimeSinceLastFailure is not TimeSpan sinceFailure)
        {
            return false;
        }

        int doublingCount = Math.Min(situation.ConsecutiveFailureCount - 1, BACKOFF_DOUBLING_LIMIT);
        TimeSpan backoff = timings.FailureBackoffBase * Math.Pow(2, doublingCount);

        return sinceFailure < (backoff < timings.FailureBackoffMaximum ? backoff : timings.FailureBackoffMaximum);
    }
}
