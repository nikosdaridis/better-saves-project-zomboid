using BetterSaves.Domain;

namespace BetterSaves.Cli.Commands;

internal static class ListCommand
{
    public static int Run(CliContext context, CommandArguments arguments)
    {
        SaveIdentity? requestedSave = arguments.GetSave();
        List<SaveIdentity> saves = requestedSave is SaveIdentity singleSave ? [singleSave] : context.ListKnownSaves();

        foreach (SaveIdentity identity in saves)
        {
            List<BackupDescriptor> backups = context.Repository.ListBackups(identity);
            Console.WriteLine($"{identity}: {backups.Count} backup(s)");
            ConsoleText.PrintBackups(backups);
            Console.WriteLine();
        }

        return ExitCodes.OK;
    }
}
