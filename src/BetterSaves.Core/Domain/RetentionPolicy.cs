using BetterSaves.Configuration;

namespace BetterSaves.Domain;

public static class RetentionPolicy
{
    public static List<BackupDescriptor> SelectBackupsToDelete(IReadOnlyList<BackupDescriptor> backupsNewestFirst, BetterSavesOptions options)
    {
        List<BackupDescriptor> backupsToDelete = [];
        HashSet<DateOnly> coveredDays = [];
        int keptRecentCount = 0;
        int keptDailyCount = 0;
        int keptPreRestoreCount = 0;

        foreach (BackupDescriptor backup in backupsNewestFirst)
        {
            if (backup.Kind == BackupKind.PreRestore)
            {
                if (keptPreRestoreCount < options.PreRestoreBackupCount)
                {
                    keptPreRestoreCount++;
                }
                else
                {
                    backupsToDelete.Add(backup);
                }

                continue;
            }

            DateOnly day = DateOnly.FromDateTime(backup.CreatedLocal);

            if (keptRecentCount < options.MaxBackupCount)
            {
                keptRecentCount++;
                coveredDays.Add(day);
                continue;
            }

            // The list is newest first, so the first backup met on an uncovered day is that day's newest.
            if (keptDailyCount < options.DailyBackupCount && coveredDays.Add(day))
            {
                keptDailyCount++;
                continue;
            }

            backupsToDelete.Add(backup);
        }

        return backupsToDelete;
    }
}
