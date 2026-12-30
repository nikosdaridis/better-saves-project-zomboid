using BetterSaves.Configuration;
using BetterSaves.Domain;

namespace BetterSaves.Tests.Domain;

public sealed class RetentionPolicyTests
{
    private const int BACKUPS_PER_HOUR = 60;

    private static readonly DateTime NEWEST_BACKUP_TIME = new(2026, 12, 2, 20, 0, 0);
    private static readonly SaveIdentity IDENTITY = new("Sandbox", "TestSave");

    [Fact]
    public void KeepsOnlyTheNewestWhenDailyBackupsAreOff()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 25, spacing: TimeSpan.FromMinutes(3));
        BetterSavesOptions options = new() { MaxBackupCount = 20, DailyBackupCount = 0 };

        List<BackupDescriptor> backupsToDelete = RetentionPolicy.SelectBackupsToDelete(backups, options, IsNeverInfected);

        Assert.Equal(backups.GetRange(20, 5), backupsToDelete);
    }

    [Fact]
    public void DeletesNothingWhileThereAreFewerThanTheMaximum()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 20, spacing: TimeSpan.FromMinutes(3));

        Assert.Empty(RetentionPolicy.SelectBackupsToDelete(backups, new BetterSavesOptions { MaxBackupCount = 20, DailyBackupCount = 0 }, IsNeverInfected));
    }

    [Fact]
    public void KeepsTheNewestBackupOfEachOlderDay()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 18, spacing: TimeSpan.FromHours(8));
        BetterSavesOptions options = new() { MaxBackupCount = 4, DailyBackupCount = 2 };

        List<BackupDescriptor> keptBackups = [.. backups.Except(RetentionPolicy.SelectBackupsToDelete(backups, options, IsNeverInfected))];

        // The newest four cover today and yesterday, so the daily ones are from the two days before.
        Assert.Equal(6, keptBackups.Count);
        Assert.Equal(backups.GetRange(0, 4), keptBackups.GetRange(0, 4));
        Assert.Equal(new DateTime(2026, 11, 30, 20, 0, 0), keptBackups[4].CreatedLocal);
        Assert.Equal(new DateTime(2026, 11, 29, 20, 0, 0), keptBackups[5].CreatedLocal);
    }

    [Fact]
    public void CountsSafetyCopiesOnTheirOwn()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 6, spacing: TimeSpan.FromMinutes(3));
        backups[0] = backups[0] with { Kind = BackupKind.PreRestore };
        backups[2] = backups[2] with { Kind = BackupKind.PreRestore };
        backups[4] = backups[4] with { Kind = BackupKind.PreRestore };
        BetterSavesOptions options = new() { MaxBackupCount = 2, DailyBackupCount = 0, PreRestoreBackupCount = 2 };

        List<BackupDescriptor> backupsToDelete = RetentionPolicy.SelectBackupsToDelete(backups, options, IsNeverInfected);

        Assert.Equal([backups[4], backups[5]], backupsToDelete);
    }

    [Theory]
    [InlineData(1, 1, 11)]
    [InlineData(20, 20, 30)]
    [InlineData(200, 200, 210)]

    // Right after the infection the last ten from before it are still among the newest.
    [InlineData(1, 50, 50)]
    [InlineData(45, 50, 55)]
    public void WhileOneOfTheNewestIsInfectedTheLastTenFromBeforeTheInfectionStayToo(int infectedCount, int maxBackupCount, int expectedKeptCount)
    {
        List<BackupDescriptor> backups = CreateBackups(count: 300, spacing: TimeSpan.FromMinutes(1));
        HashSet<BackupDescriptor> infectedBackups = [.. backups.Take(infectedCount)];
        BetterSavesOptions options = new() { MaxBackupCount = maxBackupCount, DailyBackupCount = 0 };

        List<BackupDescriptor> backupsToDelete = RetentionPolicy.SelectBackupsToDelete(backups, options, infectedBackups.Contains);

        Assert.Equal(backups.Skip(expectedKeptCount), backupsToDelete);
    }

    [Theory]
    [InlineData(20, 0.2)]
    [InlineData(20, 4.5)]
    [InlineData(50, 3)]
    [InlineData(200, 21)]
    public void WhenAnInfectionKillsTheBackupsFromRightBeforeItAreStillThere(int maxBackupCount, double hoursFromInfectionToDeath)
    {
        PlayedSave save = new(maxBackupCount);
        save.Play(hours: 5, isInfected: false);
        List<BackupDescriptor> lastHealthyBackups = [.. save.HealthyBackups.Take(RetentionPolicy.BACKUPS_FROM_BEFORE_AN_INFECTION)];

        save.Play(hoursFromInfectionToDeath, isInfected: true);

        Assert.Equal(lastHealthyBackups, save.HealthyBackups.Take(RetentionPolicy.BACKUPS_FROM_BEFORE_AN_INFECTION));
        Assert.InRange(save.Backups.Count, maxBackupCount, maxBackupCount + RetentionPolicy.BACKUPS_FROM_BEFORE_AN_INFECTION);
    }

    [Fact]
    public void InfectedAgainSoonAfterAGoBackTheLastTenHealthyOnesAreFromBothTimes()
    {
        PlayedSave save = new(maxBackupCount: 50);
        save.Play(hours: 5, isInfected: false);
        save.Play(hours: 3, isInfected: true);
        List<BackupDescriptor> healthyBeforeTheFirstInfection = [.. save.HealthyBackups];

        save.Play(hours: 3.0 / BACKUPS_PER_HOUR, isInfected: false);
        save.Play(hours: 4, isInfected: true);

        List<BackupDescriptor> healthyBackups = [.. save.HealthyBackups];
        Assert.Equal(RetentionPolicy.BACKUPS_FROM_BEFORE_AN_INFECTION, healthyBackups.Count);
        Assert.Equal(healthyBeforeTheFirstInfection.Take(7), healthyBackups.Skip(3));
    }

    [Fact]
    public void TheBackupsFromBeforeAnInfectionGoWithTheLastInfectedOneOfTheNewest()
    {
        PlayedSave save = new(maxBackupCount: 50);
        save.Play(hours: 5, isInfected: false);
        save.Play(hours: 3, isInfected: true);
        List<BackupDescriptor> healthyBeforeTheInfection = [.. save.HealthyBackups];

        // As with a new character after the death.
        save.Play(hours: 49.0 / BACKUPS_PER_HOUR, isInfected: false);
        Assert.Empty(healthyBeforeTheInfection.Except(save.Backups));

        save.Play(hours: 1.0 / BACKUPS_PER_HOUR, isInfected: false);
        Assert.Empty(healthyBeforeTheInfection.Intersect(save.Backups));
        Assert.Equal(50, save.Backups.Count);
    }

    [Fact]
    public void AnInfectionNeverCostsABackupAndKeepsAtMostTenMore()
    {
        const int ROUND_COUNT = 300;
        const int MAXIMUM_LIST_LENGTH = 300;
        const int MINUTES_PER_DAY = 1_440;

        Random random = new(65);

        for (int round = 0; round < ROUND_COUNT; round++)
        {
            BetterSavesOptions options = new() { MaxBackupCount = random.Next(1, 201), DailyBackupCount = random.Next(31), PreRestoreBackupCount = random.Next(5) };
            List<BackupDescriptor> backups = CreateBackups(random.Next(MAXIMUM_LIST_LENGTH), TimeSpan.FromMinutes(random.Next(1, MINUTES_PER_DAY)));
            HashSet<BackupDescriptor> infectedBackups = [];
            bool isInfected = false;

            for (int backupIndex = 0; backupIndex < backups.Count; backupIndex++)
            {
                isInfected ^= random.Next(25) == 0;
                backups[backupIndex] = backups[backupIndex] with { Kind = random.Next(12) == 0 ? BackupKind.PreRestore : BackupKind.Scheduled };

                if (isInfected)
                {
                    infectedBackups.Add(backups[backupIndex]);
                }
            }

            List<BackupDescriptor> deletedWithoutInfection = RetentionPolicy.SelectBackupsToDelete(backups, options, IsNeverInfected);
            List<BackupDescriptor> deletedWithInfection = RetentionPolicy.SelectBackupsToDelete(backups, options, infectedBackups.Contains);

            Assert.Empty(deletedWithInfection.Except(deletedWithoutInfection));
            Assert.InRange(deletedWithoutInfection.Count - deletedWithInfection.Count, 0, RetentionPolicy.BACKUPS_FROM_BEFORE_AN_INFECTION);
        }
    }

    private static bool IsNeverInfected(BackupDescriptor backup) => false;

    private static List<BackupDescriptor> CreateBackups(int count, TimeSpan spacing)
    {
        List<BackupDescriptor> backups = new(count);

        for (int backupIndex = 0; backupIndex < count; backupIndex++)
        {
            backups.Add(CreateBackup(NEWEST_BACKUP_TIME - (spacing * backupIndex)));
        }

        return backups;
    }

    private static BackupDescriptor CreateBackup(DateTime createdLocal) => new()
    {
        FilePath = BackupNaming.BuildFileName(createdLocal, BackupKind.Scheduled, SaveCompleteness.FullSave),
        Identity = IDENTITY,
        CreatedLocal = createdLocal,
        Kind = BackupKind.Scheduled,
        Completeness = SaveCompleteness.FullSave,
        SizeBytes = 1
    };

    /// <summary>
    /// A save with one backup for each minute played, which deletes after every backup as the watcher does.
    /// </summary>
    private sealed class PlayedSave(int maxBackupCount)
    {
        private readonly BetterSavesOptions _options = new() { MaxBackupCount = maxBackupCount, DailyBackupCount = 0 };
        private readonly HashSet<BackupDescriptor> _infectedBackups = [];
        private DateTime _now = NEWEST_BACKUP_TIME;

        public List<BackupDescriptor> Backups { get; private set; } = [];

        public IEnumerable<BackupDescriptor> HealthyBackups => Backups.Where(backup => !_infectedBackups.Contains(backup));

        public void Play(double hours, bool isInfected)
        {
            for (int leftCount = (int)Math.Round(hours * BACKUPS_PER_HOUR); leftCount > 0; leftCount--)
            {
                _now = _now.AddMinutes(1);
                BackupDescriptor backup = CreateBackup(_now);

                if (isInfected)
                {
                    _infectedBackups.Add(backup);
                }

                Backups.Insert(0, backup);
                Backups = [.. Backups.Except(RetentionPolicy.SelectBackupsToDelete(Backups, _options, _infectedBackups.Contains))];
            }
        }
    }
}
