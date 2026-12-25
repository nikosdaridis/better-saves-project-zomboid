using BetterSaves.Domain;
using BetterSaves.Storage;

namespace BetterSaves.Cli.Commands;

internal static class VerifyCommand
{
    public static int Run(CliContext context, CommandArguments arguments, CancellationToken cancellationToken)
    {
        SaveIdentity? requestedSave = arguments.GetSave();
        List<SaveIdentity> saves = requestedSave is SaveIdentity singleSave ? [singleSave] : context.Repository.ListSavesWithBackups();
        int checkedCount = 0;
        int damagedCount = 0;

        foreach (SaveIdentity identity in saves)
        {
            foreach (BackupDescriptor backup in context.Repository.ListBackups(identity))
            {
                cancellationToken.ThrowIfCancellationRequested();
                BackupVerification verification = BackupVerifier.Verify(backup.FilePath, cancellationToken);

                // The watcher deletes old backups while this runs, but not the folder they are all in.
                if (!verification.IsValid && !File.Exists(backup.FilePath) && Directory.Exists(context.Paths.BackupRootPath))
                {
                    Console.WriteLine($"GONE     {identity}  {backup.FileName}: deleted since the check began");
                    continue;
                }

                checkedCount++;

                if (verification.IsValid)
                {
                    Console.WriteLine($"OK       {identity}  {backup.FileName}");
                }
                else
                {
                    damagedCount++;
                    Console.WriteLine($"DAMAGED  {identity}  {backup.FileName}: {verification.Problem}");
                }
            }
        }

        Console.WriteLine($"{checkedCount} backup(s) checked, {damagedCount} damaged.");
        return damagedCount == 0 ? ExitCodes.OK : ExitCodes.FAILED;
    }
}
