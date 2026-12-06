using BetterSaves.Configuration;
using BetterSaves.Domain;

namespace BetterSaves.Tests.Domain;

public sealed class RetentionPolicyTests
{
    private static readonly DateTime NEWEST_BACKUP_TIME = new(2026, 12, 2, 20, 0, 0);
    private static readonly SaveIdentity IDENTITY = new("Sandbox", "TestSave");

    [Fact]
    public void KeepsOnlyTheNewestWhenDailyBackupsAreOff()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 25, spacing: TimeSpan.FromMinutes(3));
        BetterSavesOptions options = new() { MaxBackupCount = 20, DailyBackupCount = 0 };

        List<BackupDescriptor> backupsToDelete = RetentionPolicy.SelectBackupsToDelete(backups, options);

        Assert.Equal(backups.GetRange(20, 5), backupsToDelete);
    }

    [Fact]
    public void DeletesNothingWhileThereAreFewerThanTheMaximum()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 20, spacing: TimeSpan.FromMinutes(3));

        Assert.Empty(RetentionPolicy.SelectBackupsToDelete(backups, new BetterSavesOptions { MaxBackupCount = 20, DailyBackupCount = 0 }));
    }

    [Fact]
    public void KeepsTheNewestBackupOfEachOlderDay()
    {
        List<BackupDescriptor> backups = CreateBackups(count: 18, spacing: TimeSpan.FromHours(8));
        BetterSavesOptions options = new() { MaxBackupCount = 4, DailyBackupCount = 2 };

        List<BackupDescriptor> keptBackups = [.. backups.Except(RetentionPolicy.SelectBackupsToDelete(backups, options))];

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

        List<BackupDescriptor> backupsToDelete = RetentionPolicy.SelectBackupsToDelete(backups, options);

        Assert.Equal([backups[4], backups[5]], backupsToDelete);
    }

    private static List<BackupDescriptor> CreateBackups(int count, TimeSpan spacing)
    {
        List<BackupDescriptor> backups = new(count);

        for (int backupIndex = 0; backupIndex < count; backupIndex++)
        {
            DateTime createdLocal = NEWEST_BACKUP_TIME - (spacing * backupIndex);

            backups.Add(new BackupDescriptor
            {
                FilePath = BackupNaming.BuildFileName(createdLocal, BackupKind.Scheduled, SaveCompleteness.FullSave),
                Identity = IDENTITY,
                CreatedLocal = createdLocal,
                Kind = BackupKind.Scheduled,
                Completeness = SaveCompleteness.FullSave,
                SizeBytes = 1
            });
        }

        return backups;
    }
}
