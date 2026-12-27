using BetterSaves.Configuration;
using BetterSaves.Domain;

namespace BetterSaves.Tests.Domain;

public sealed class BackupPlannerTests
{
    private static readonly TimeSpan BACKUP_INTERVAL = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan SHORTEST_BACKUP_INTERVAL = TimeSpan.FromSeconds(30);
    private static readonly WatcherTimings TIMINGS = new();

    private static readonly SaveSituation DUE_WITH_MOD = new()
    {
        HasUnsavedChanges = true,
        TimeSinceLastBackup = BACKUP_INTERVAL,
        QuietFor = TimeSpan.FromSeconds(1),
        IsSaveLoaded = true,
        IsModActive = true,
        WrittenWithoutModFor = null,
        PlayerState = PlayerState.Alive,
        HasManualRequest = false,
        HasUnbackedGameSave = false,
        IsFullSaveWelcome = false,
        IsGamePaused = false,
        ConsecutiveFailureCount = 0,
        TimeSinceLastFailure = null
    };

    // A minute after the last backup, while the character sleeps or the game stands paused.
    private static readonly SaveSituation FULL_SAVE_MOMENT = DUE_WITH_MOD with
    {
        TimeSinceLastBackup = TIMINGS.MinimumBackupSpacing,
        IsFullSaveWelcome = true
    };

    [Fact]
    public void AsksTheModWhenTheIntervalHasPassed()
    {
        Assert.Equal(new BackupPlan(BackupStep.AskModToSave, BackupKind.Scheduled), Plan(DUE_WITH_MOD));
    }

    [Fact]
    public void WaitsBeforeTheIntervalHasPassed()
    {
        Assert.Equal(BackupStep.Wait, Plan(DUE_WITH_MOD with { TimeSinceLastBackup = BACKUP_INTERVAL - TimeSpan.FromSeconds(1) }).Step);
    }

    [Fact]
    public void WaitsWhenNothingChanged()
    {
        Assert.Equal(BackupStep.Wait, Plan(DUE_WITH_MOD with { HasUnsavedChanges = false, TimeSinceLastBackup = TimeSpan.FromHours(5) }).Step);
    }

    [Fact]
    public void BacksUpASaveWithoutAnyBackupAtOnce()
    {
        Assert.Equal(BackupStep.AskModToSave, Plan(DUE_WITH_MOD with { TimeSinceLastBackup = null }).Step);
    }

    [Fact]
    public void CopiesHotAtOnceWhenTheModIsThereButMustNotSaveTheGame()
    {
        Assert.Equal(new BackupPlan(BackupStep.CaptureHot, BackupKind.Scheduled), Plan(DUE_WITH_MOD with { IsModActive = false, PlayerState = PlayerState.Unknown }));
    }

    [Theory]
    [InlineData(299, BackupStep.Wait)]
    [InlineData(300, BackupStep.CaptureHot)]
    public void CopiesWithoutTheModOnlyOnceTheGameHasWrittenForFiveMinutes(int secondsWritten, BackupStep expectedStep)
    {
        SaveSituation situation = DUE_WITH_MOD with
        {
            IsModActive = false,
            WrittenWithoutModFor = TimeSpan.FromSeconds(secondsWritten),
            PlayerState = PlayerState.Unknown
        };

        Assert.Equal(new BackupPlan(expectedStep, BackupKind.Scheduled), Plan(situation));
        Assert.Equal(new BackupPlan(BackupStep.CaptureHot, BackupKind.Manual), Plan(situation with { HasManualRequest = true }));
    }

    [Fact]
    public void WaitsWhileTheGameIsPausedAndNoFullSaveIsDue()
    {
        SaveSituation pausedGame = DUE_WITH_MOD with { IsGamePaused = true };

        Assert.Equal(BackupPlan.Wait, Plan(pausedGame));
        Assert.Equal(new BackupPlan(BackupStep.AskModToSave, BackupKind.Scheduled), Plan(pausedGame with { IsFullSaveWelcome = true }));
        Assert.Equal(new BackupPlan(BackupStep.AskModToSave, BackupKind.Manual), Plan(pausedGame with { HasManualRequest = true }));
        Assert.Equal(new BackupPlan(BackupStep.CaptureAfterGameSave, BackupKind.GameSave), Plan(pausedGame with { HasUnbackedGameSave = true }));
    }

    [Fact]
    public void MakesNoScheduledBackupOfADeadCharacter()
    {
        Assert.Equal(BackupStep.Wait, Plan(DUE_WITH_MOD with { PlayerState = PlayerState.Dead }).Step);
    }

    [Fact]
    public void CopiesRightAfterAFullSaveTheGameMadeOnItsOwn()
    {
        SaveSituation situation = DUE_WITH_MOD with { HasUnbackedGameSave = true, TimeSinceLastBackup = TIMINGS.MinimumBackupSpacing };

        Assert.Equal(new BackupPlan(BackupStep.CaptureAfterGameSave, BackupKind.GameSave), Plan(situation));
    }

    [Fact]
    public void DoesNotCopyAGameSaveThatFollowsABackupTooClosely()
    {
        SaveSituation situation = DUE_WITH_MOD with { HasUnbackedGameSave = true, TimeSinceLastBackup = TimeSpan.FromSeconds(5) };

        Assert.Equal(BackupStep.Wait, Plan(situation).Step);
    }

    [Theory]
    [InlineData(29, BackupStep.Wait)]
    [InlineData(30, BackupStep.CaptureAfterGameSave)]
    public void EveryThirtySecondsAGameSaveIsCopiedAsSoonAsABackupIsDue(int secondsSinceBackup, BackupStep expectedStep)
    {
        SaveSituation situation = DUE_WITH_MOD with { HasUnbackedGameSave = true, TimeSinceLastBackup = TimeSpan.FromSeconds(secondsSinceBackup) };

        Assert.Equal(expectedStep, BackupPlanner.Plan(situation, SHORTEST_BACKUP_INTERVAL, TIMINGS).Step);
    }

    [Fact]
    public void CopiesASaveTheGameNoLongerHasLoadedOnceItIsQuiet()
    {
        SaveSituation closedSave = DUE_WITH_MOD with { IsSaveLoaded = false, IsModActive = false, TimeSinceLastBackup = TimeSpan.FromSeconds(10) };

        Assert.Equal(BackupStep.Wait, Plan(closedSave with { QuietFor = TimeSpan.FromSeconds(1) }).Step);
        Assert.Equal(new BackupPlan(BackupStep.CaptureClosed, BackupKind.SessionEnd), Plan(closedSave with { QuietFor = TIMINGS.ClosedSaveQuiet }));
    }

    [Fact]
    public void AManualRequestIgnoresTheIntervalAndUnchangedFiles()
    {
        SaveSituation situation = DUE_WITH_MOD with { HasManualRequest = true, HasUnsavedChanges = false, TimeSinceLastBackup = TimeSpan.FromSeconds(5) };

        Assert.Equal(new BackupPlan(BackupStep.AskModToSave, BackupKind.Manual), Plan(situation));
        Assert.Equal(new BackupPlan(BackupStep.CaptureHot, BackupKind.Manual), Plan(situation with { PlayerState = PlayerState.Dead }));
        Assert.Equal(new BackupPlan(BackupStep.CaptureClosed, BackupKind.Manual), Plan(situation with { IsSaveLoaded = false, QuietFor = TimeSpan.FromMinutes(1) }));
    }

    [Theory]
    [InlineData(1, 29, BackupStep.Wait)]
    [InlineData(1, 30, BackupStep.AskModToSave)]
    [InlineData(2, 59, BackupStep.Wait)]
    [InlineData(2, 60, BackupStep.AskModToSave)]
    [InlineData(30, 599, BackupStep.Wait)]
    [InlineData(30, 600, BackupStep.AskModToSave)]
    public void WaitsLongerAfterEveryFailure(int consecutiveFailureCount, int secondsSinceFailure, BackupStep expectedStep)
    {
        SaveSituation situation = DUE_WITH_MOD with
        {
            ConsecutiveFailureCount = consecutiveFailureCount,
            TimeSinceLastFailure = TimeSpan.FromSeconds(secondsSinceFailure)
        };

        Assert.Equal(expectedStep, Plan(situation).Step);
    }

    [Theory]
    [InlineData(29, BackupStep.Wait)]
    [InlineData(30, BackupStep.AskModToSave)]
    [InlineData(31, BackupStep.AskModToSave)]
    public void EveryThirtySecondsTheModIsAskedBeforeEachBackup(int secondsSinceBackup, BackupStep expectedStep)
    {
        SaveSituation situation = DUE_WITH_MOD with { TimeSinceLastBackup = TimeSpan.FromSeconds(secondsSinceBackup) };

        Assert.Equal(expectedStep, BackupPlanner.Plan(situation, SHORTEST_BACKUP_INTERVAL, TIMINGS).Step);
    }

    [Fact]
    public void AsksTheModAtOnceWhenTheMomentSuitsTheFullSave()
    {
        Assert.Equal(new BackupPlan(BackupStep.AskModToSave, BackupKind.Scheduled), Plan(FULL_SAVE_MOMENT));
        Assert.Equal(BackupStep.Wait, Plan(FULL_SAVE_MOMENT with { IsFullSaveWelcome = false }).Step);
    }

    [Fact]
    public void AMomentForTheFullSaveStillKeepsTwoBackupsAMinuteApart()
    {
        SaveSituation situation = FULL_SAVE_MOMENT with { TimeSinceLastBackup = TIMINGS.MinimumBackupSpacing - TimeSpan.FromSeconds(1) };

        Assert.Equal(BackupStep.Wait, Plan(situation).Step);
    }

    [Fact]
    public void AMomentForTheFullSaveNeedsTheModAndALivingCharacter()
    {
        Assert.Equal(BackupStep.Wait, Plan(FULL_SAVE_MOMENT with { PlayerState = PlayerState.Dead }).Step);

        // Without the mod nobody makes the full save, so the backup waits for its time as before.
        Assert.Equal(BackupStep.Wait, Plan(FULL_SAVE_MOMENT with { IsModActive = false, PlayerState = PlayerState.Unknown }).Step);
    }

    [Fact]
    public void AMomentForTheFullSaveNeedsNoChangedFilesBecauseAPausedGameWritesNothing()
    {
        Assert.Equal(new BackupPlan(BackupStep.AskModToSave, BackupKind.Scheduled), Plan(FULL_SAVE_MOMENT with { HasUnsavedChanges = false }));

        // Without the moment, a save that has not changed needs no backup, however long ago the last one was.
        Assert.Equal(BackupStep.Wait, Plan(DUE_WITH_MOD with { HasUnsavedChanges = false }).Step);

        // A moment the mod can no longer serve does not make the watcher copy an unchanged save on its own.
        SaveSituation unchangedWithoutMod = FULL_SAVE_MOMENT with
        {
            HasUnsavedChanges = false,
            IsModActive = false,
            PlayerState = PlayerState.Unknown,
            TimeSinceLastBackup = BACKUP_INTERVAL
        };
        Assert.Equal(BackupStep.Wait, Plan(unchangedWithoutMod).Step);
    }

    private static BackupPlan Plan(SaveSituation situation) => BackupPlanner.Plan(situation, BACKUP_INTERVAL, TIMINGS);
}
