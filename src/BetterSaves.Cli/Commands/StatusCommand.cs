using System.Globalization;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Watching;

namespace BetterSaves.Cli.Commands;

internal static class StatusCommand
{
    public static int Run(CliContext context)
    {
        foreach (string recoveryMessage in context.Restorer.RecoverInterruptedRestores())
        {
            Console.WriteLine($"NOTE: {recoveryMessage}");
        }

        WatcherStatus? watcherStatus = context.FindRunningWatcher();
        WatcherStatus? lastStatus = watcherStatus ?? WatcherStatusStore.TryRead(context.Paths.StatusFilePath);
        GameProcessInfo? game = context.FindGame();

        string watcherText = watcherStatus switch
        {
            null => "NOT RUNNING - no automatic backups",
            { WatcherProcessId: 0 } => "running (it has only just started)",
            _ => $"running (process {watcherStatus.WatcherProcessId}, version {watcherStatus.WatcherVersion})"
        };

        Console.WriteLine($"Watcher        {watcherText}");
        Console.WriteLine($"Game           {(game is null ? "not running" : $"running (process {game.ProcessId})")}");

        if (watcherStatus is not null && game is not null)
        {
            Console.WriteLine(watcherStatus.IsModActive
                ? $"Companion mod  answering for {watcherStatus.ModSave} (version {watcherStatus.ModVersion}): the game is saved before each backup"
                : "Companion mod  NOT answering: backups hold only what the game hot-saved. Enable the mod for this save.");
        }

        string dailyText = context.Options.DailyBackupCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $" + one per day for {context.Options.DailyBackupCount} days")
            : string.Empty;

        string saveText = context.Options.SaveGameBeforeBackup
            ? "the game saved before each backup without stopping it"
            : "the game not saved before a backup";

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Settings       every {IntervalText.Describe(context.Options.BackupInterval)}, keep the newest {context.Options.MaxBackupCount}{dailyText}, {saveText}"));
        Console.WriteLine($"Backups in     {context.Paths.BackupRootPath}");

        if (lastStatus?.LastBackupUtc is DateTimeOffset lastBackupUtc)
        {
            Console.WriteLine($"Last backup    {lastStatus.LastBackupFile} of {lastStatus.LastBackupSave}, {ConsoleText.FormatAge(DateTimeOffset.UtcNow - lastBackupUtc)}");
        }

        if (lastStatus?.LastFullSaveDurationMilliseconds is long fullSaveMilliseconds)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Full save      held the game for {fullSaveMilliseconds} ms last time"));
        }

        if (lastStatus?.LastError is string lastError && lastStatus.LastErrorUtc is DateTimeOffset lastErrorUtc)
        {
            Console.WriteLine($"Last problem   {lastError} ({ConsoleText.FormatAge(DateTimeOffset.UtcNow - lastErrorUtc)})");
        }

        Console.WriteLine();

        foreach (SaveIdentity identity in context.ListKnownSaves())
        {
            PrintSave(context, identity);
        }

        return ExitCodes.OK;
    }

    private static void PrintSave(CliContext context, SaveIdentity identity)
    {
        List<BackupDescriptor> backups = context.Repository.ListBackups(identity);
        string saveDirectoryPath = context.Paths.GetSaveDirectoryPath(identity);
        long totalBackupBytes = 0;

        foreach (BackupDescriptor backup in backups)
        {
            totalBackupBytes += backup.SizeBytes;
        }

        string saveState = Directory.Exists(saveDirectoryPath) ? string.Empty : "  (the save itself no longer exists)";
        Console.WriteLine($"{identity}{saveState}");

        List<FileUserInfo> fileUsers = SaveUsageInspector.FindProcessesWithOpenFiles(saveDirectoryPath);

        if (fileUsers.Count > 0)
        {
            Console.WriteLine($"  open in      {string.Join(", ", fileUsers.ConvertAll(static fileUser => $"{fileUser.ApplicationName} (process {fileUser.ProcessId})"))}");
        }

        if (backups.Count == 0)
        {
            Console.WriteLine("  no backups yet");
        }
        else
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {backups.Count} backups, {ConsoleText.FormatSize(totalBackupBytes)}, newest {ConsoleText.FormatAge(DateTime.Now - backups[0].CreatedLocal)} ({ConsoleText.DescribeCompleteness(backups[0].Completeness)})"));
        }

        Console.WriteLine();
    }
}
