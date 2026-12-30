using BetterSaves.Configuration;

namespace BetterSaves.Domain;

public static class RetentionPolicy
{
    public const int BACKUPS_FROM_BEFORE_AN_INFECTION = 10;

    /// <summary>
    /// An infection kills only after hours of play, so while one of the newest backups holds it, the last ones from before it stay too.
    /// </summary>
    public static List<BackupDescriptor> SelectBackupsToDelete(
        IReadOnlyList<BackupDescriptor> backupsNewestFirst,
        BetterSavesOptions options,
        Func<BackupDescriptor, bool> isInfected)
    {
        List<BackupDescriptor> backupsToDelete = [];
        HashSet<DateOnly> coveredDays = [];
        int keptRecentCount = 0;
        int keptDailyCount = 0;
        int keptPreRestoreCount = 0;
        int keptFromBeforeInfectionCount = 0;
        bool hasRecentInfection = false;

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
            bool isRecent = keptRecentCount < options.MaxBackupCount;
            bool isBackupInfected = isInfected(backup);
            hasRecentInfection |= isRecent && isBackupInfected;
            bool isFromBeforeInfection = hasRecentInfection && !isBackupInfected && keptFromBeforeInfectionCount < BACKUPS_FROM_BEFORE_AN_INFECTION;

            // The recent ones count too, so that the ten are the last ones before the infection.
            if (isFromBeforeInfection)
            {
                keptFromBeforeInfectionCount++;
            }

            if (isRecent)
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

            if (!isFromBeforeInfection)
            {
                backupsToDelete.Add(backup);
            }
        }

        return backupsToDelete;
    }
}
