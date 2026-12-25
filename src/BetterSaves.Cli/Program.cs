using System.Text;
using BetterSaves.Cli.Commands;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;

namespace BetterSaves.Cli;

internal static class Program
{
    private const string STATUS_COMMAND = "status";
    private const string LIST_COMMAND = "list";
    private const string RESTORE_COMMAND = "restore";
    private const string VERIFY_COMMAND = "verify";
    private const string HELP_COMMAND = "help";
    private const string VERSION_COMMAND = "version";

    private static int Main(string[] arguments)
    {
        if (arguments.Length > 0 || !ConsoleWindow.IsOwn())
        {
            return Run(arguments);
        }

        int exitCode = Run([RESTORE_COMMAND]);
        ConsoleWindow.WaitForKey();
        return exitCode;
    }

    private static int Run(string[] arguments)
    {
        string commandName = arguments.Length > 0 ? arguments[0].ToLowerInvariant() : HELP_COMMAND;

        try
        {
            UseUnicodeOutput();

            ReadOnlySpan<string> optionArguments = arguments.Length > 1 ? arguments.AsSpan(1) : ReadOnlySpan<string>.Empty;
            CommandArguments commandArguments = new(optionArguments);

            // Never disposed, because the handler of a Ctrl+C can still run after the command has ended.
            CancellationTokenSource cancellationSource = new();
            Console.CancelKeyPress += (_, cancelArguments) =>
            {
                cancelArguments.Cancel = true;
                cancellationSource.Cancel();
            };

            if (commandName is HELP_COMMAND or "--help" or "-h" or "/?")
            {
                PrintHelp();
                return ExitCodes.OK;
            }

            if (commandName is VERSION_COMMAND or "--version")
            {
                PrintVersion();
                return ExitCodes.OK;
            }

            CliContext context = CliContext.Create();

            Func<int> runCommand = commandName switch
            {
                STATUS_COMMAND => () => StatusCommand.Run(context),
                LIST_COMMAND => () => ListCommand.Run(context, commandArguments),
                RESTORE_COMMAND => () => RestoreCommand.Run(context, commandArguments, cancellationSource),
                VERIFY_COMMAND => () => VerifyCommand.Run(context, commandArguments, cancellationSource.Token),
                _ => () =>
                {
                    Console.Error.WriteLine($"Unknown command: {commandName}");
                    PrintHelp();
                    return ExitCodes.USAGE;
                }
            };

            return runCommand();
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return ExitCodes.FAILED;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException or ArgumentException
            or PlatformNotSupportedException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"Error: {exception.Message}");
            return ExitCodes.FAILED;
        }
    }

    private static void UseUnicodeOutput()
    {
        if (!Console.IsOutputRedirected && !Console.IsErrorRedirected)
        {
            // Any other encoding would stay behind as the code page of the player's console.
            Console.OutputEncoding = Encoding.Unicode;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine(
            $"""
            Better Saves - automatic backups of Project Zomboid saves

            Usage: BetterSaves <command> [options]

              {STATUS_COMMAND,-14} What the watcher is doing, and the backups of every save.
              {LIST_COMMAND,-14} The backups of a save.                       [--save <GameMode/SaveName>]
              {RESTORE_COMMAND,-14} Put a backup back in place of the save.      [--save <...>] [--backup <number|file>]
              {VERIFY_COMMAND,-14} Check that backups are intact.               [--save <GameMode/SaveName>]
              {VERSION_COMMAND,-14} The version.

            Settings are in {BetterSavesPaths.GetConfigurationFilePath(BetterSavesPaths.ResolveHomeDirectoryPath())}
            Backup files end in {BackupNaming.BACKUP_FILE_EXTENSION} and are ordinary zip archives: a save can also be restored by hand by unpacking one.
            """);
    }

    private static void PrintVersion()
    {
        Console.WriteLine($"Better Saves {ToolVersion.Text}");
    }
}
