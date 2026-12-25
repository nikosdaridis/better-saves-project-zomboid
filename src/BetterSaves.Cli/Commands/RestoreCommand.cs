using System.Globalization;
using System.Runtime.InteropServices;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Restore;
using BetterSaves.Storage;

namespace BetterSaves.Cli.Commands;

internal static class RestoreCommand
{
    private static readonly TimeSpan MINIMUM_QUIET_BEFORE_RESTORE = TimeSpan.FromSeconds(15);

    public static int Run(CliContext context, CommandArguments arguments, CancellationTokenSource cancellationSource)
    {
        foreach (string recoveryMessage in context.Restorer.RecoverInterruptedRestores())
        {
            Console.WriteLine($"NOTE: {recoveryMessage}");
        }

        if (!TryChooseSave(context, arguments, out SaveIdentity identity))
        {
            return ExitCodes.FAILED;
        }

        List<BackupDescriptor> backups = context.Repository.ListBackups(identity);

        if (backups.Count == 0)
        {
            Console.Error.WriteLine($"{identity} has no backups.");
            return ExitCodes.FAILED;
        }

        if (!TryChooseBackup(arguments, identity, backups, out BackupDescriptor? chosenBackup) || chosenBackup is null)
        {
            return ExitCodes.FAILED;
        }

        if (!IsSafeToReplace(context, identity))
        {
            return ExitCodes.FAILED;
        }

        PrintBackupDetails(chosenBackup);

        if (!ConsoleText.Confirm($"Replace {identity} with this backup? The save as it is now is kept as a safety backup."))
        {
            Console.WriteLine("Nothing was changed.");
            return ExitCodes.FAILED;
        }

        Console.WriteLine("Restoring. A large save can take a minute.");
        RestoreResult result = RestoreUnlessWindowCloses(context.Restorer, chosenBackup, cancellationSource);

        Console.WriteLine($"Restored {result.FileCount} files of {identity} from {chosenBackup.FileName}.");
        Console.WriteLine(result switch
        {
            { SafetyBackup: BackupDescriptor safetyBackup } => $"The save as it was is kept as {safetyBackup.FileName}.",
            { UnpackedPreviousStatePath: string previousStatePath } => $"NOTE: the save as it was could not be packed into a safety backup. It is kept as it is in {previousStatePath} and is packed the next time Better Saves starts.",
            _ => "There was no save to keep."
        });
        Console.WriteLine("Load the save from the game's main menu.");
        return ExitCodes.OK;
    }

    private static bool TryChooseSave(CliContext context, CommandArguments arguments, out SaveIdentity identity)
    {
        List<SaveIdentity> savesWithBackups = context.Repository.ListSavesWithBackups();

        if (arguments.GetSave() is SaveIdentity requestedSave)
        {
            // The save's folder gets the name that is used here, so capitals typed otherwise would rename it.
            int saveIndex = savesWithBackups.IndexOf(requestedSave);
            identity = saveIndex < 0 ? requestedSave : savesWithBackups[saveIndex];
            return true;
        }

        identity = default;

        if (savesWithBackups.Count == 0)
        {
            Console.Error.WriteLine("There are no backups yet.");
            return false;
        }

        if (savesWithBackups.Count == 1)
        {
            identity = savesWithBackups[0];
            return true;
        }

        Console.WriteLine("Saves with backups:");

        for (int saveIndex = 0; saveIndex < savesWithBackups.Count; saveIndex++)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {saveIndex + 1,3}  {savesWithBackups[saveIndex]}"));
        }

        if (!TryReadNumber("Which save?", savesWithBackups.Count, out int chosenNumber))
        {
            return false;
        }

        identity = savesWithBackups[chosenNumber - 1];
        return true;
    }

    private static bool TryChooseBackup(CommandArguments arguments, SaveIdentity identity, List<BackupDescriptor> backups, out BackupDescriptor? chosenBackup)
    {
        chosenBackup = null;
        string? requestedBackup = arguments.GetValue(CommandArguments.BACKUP_OPTION);

        if (requestedBackup is null)
        {
            Console.WriteLine($"Backups of {identity}, newest last:");
            ConsoleText.PrintBackups(backups);

            if (!TryReadNumber("Which backup?", backups.Count, out int chosenNumber))
            {
                return false;
            }

            chosenBackup = backups[chosenNumber - 1];
            return true;
        }

        if (int.TryParse(requestedBackup, NumberStyles.None, CultureInfo.InvariantCulture, out int requestedNumber))
        {
            if (requestedNumber < 1 || requestedNumber > backups.Count)
            {
                Console.Error.WriteLine($"{CommandArguments.BACKUP_OPTION} {requestedNumber} does not exist: {identity} has {backups.Count} backup(s).");
                return false;
            }

            chosenBackup = backups[requestedNumber - 1];
            return true;
        }

        chosenBackup = backups.Find(backup => string.Equals(backup.FileName, Path.GetFileName(requestedBackup), StringComparison.OrdinalIgnoreCase));

        if (chosenBackup is null)
        {
            Console.Error.WriteLine($"{identity} has no backup named {requestedBackup}.");
            return false;
        }

        return true;
    }

    private static bool IsSafeToReplace(CliContext context, SaveIdentity identity)
    {
        string saveDirectoryPath = context.Paths.GetSaveDirectoryPath(identity);
        List<FileUserInfo> fileUsers = SaveUsageInspector.FindProcessesWithOpenFiles(saveDirectoryPath);

        if (fileUsers.Count > 0)
        {
            Console.Error.WriteLine($"{identity} is open in {string.Join(", ", fileUsers.ConvertAll(static fileUser => fileUser.ApplicationName))}.");
            Console.Error.WriteLine("Quit to the game's main menu, or close the game, then try again. Nothing was changed.");
            return false;
        }

        if (context.FindGame() is null)
        {
            return true;
        }

        if (SaveLocator.FindNewestWriteUtc(saveDirectoryPath) is DateTimeOffset newestWriteUtc
            && DateTimeOffset.UtcNow - newestWriteUtc < MINIMUM_QUIET_BEFORE_RESTORE)
        {
            Console.Error.WriteLine($"The game wrote to {identity} a moment ago. Quit to the game's main menu, wait a few seconds and try again. Nothing was changed.");
            return false;
        }

        Console.WriteLine("The game is running. Only continue if it shows the MAIN MENU and this save is not loaded.");

        if (ConsoleText.Confirm("Is the game at the main menu?"))
        {
            return true;
        }

        Console.WriteLine("Nothing was changed.");
        return false;
    }

    private static RestoreResult RestoreUnlessWindowCloses(SaveRestorer restorer, BackupDescriptor backup, CancellationTokenSource cancellationSource)
    {
        TaskCompletionSource restoreEnd = new();

        // Windows ends the program once this returns, and by then the save must be back in its folder.
        using PosixSignalRegistration closeRegistration = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ =>
        {
            cancellationSource.Cancel();
            restoreEnd.Task.Wait();
        });

        try
        {
            return restorer.Restore(backup, cancellationSource.Token);
        }
        finally
        {
            restoreEnd.SetResult();
        }
    }

    private static void PrintBackupDetails(BackupDescriptor backup)
    {
        BackupManifest? manifest = BackupVerifier.TryReadManifest(backup.FilePath);

        Console.WriteLine();
        Console.WriteLine($"  Backup     {backup.FileName}");
        Console.WriteLine($"  Made       {ConsoleText.FormatLocalTime(backup.CreatedLocal)} ({ConsoleText.FormatAge(DateTime.Now - backup.CreatedLocal)}), {ConsoleText.DescribeKind(backup.Kind)}, {ConsoleText.DescribeCompleteness(backup.Completeness)}");

        if (manifest is not null)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Content    {manifest.FileCount} files, {ConsoleText.FormatSize(manifest.TotalBytes)} unpacked"));

            if (manifest.Game?.CharacterName is string characterName)
            {
                Console.WriteLine($"  In game    {characterName}, {manifest.Game.GameDateText}");
            }
        }

        Console.WriteLine();
    }

    private static bool TryReadNumber(string question, int maximum, out int number)
    {
        Console.Write(string.Create(CultureInfo.InvariantCulture, $"{question} [1-{maximum}, Enter to cancel] "));
        string? answer = Console.ReadLine()?.Trim();

        if (int.TryParse(answer, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= 1 && number <= maximum)
        {
            return true;
        }

        Console.WriteLine("Nothing was changed.");
        number = 0;
        return false;
    }
}
