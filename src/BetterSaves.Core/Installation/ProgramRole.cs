namespace BetterSaves.Installation;

public enum ProgramRole
{
    /// <summary>
    /// Watches the saves and makes the backups.
    /// </summary>
    Watcher,

    /// <summary>
    /// Asks the running watcher to end and waits until it has.
    /// </summary>
    Stop,

    /// <summary>
    /// Starts the watcher as a process of its own and ends at once.
    /// </summary>
    Start
}

public enum SwitchResult
{
    Done,
    AlreadySo,
    Failed
}

public static class ProgramRoles
{
    public const string STOP_OPTION = "--stop";

    public const string START_OPTION = "--start";

    /// <summary>
    /// For the Start menu, where a press that changes nothing must say why.
    /// </summary>
    public const string SHOW_RESULT_OPTION = "--show-result";

    public static ProgramRole Decide(ReadOnlySpan<string> arguments)
    {
        bool isStartRequested = false;

        foreach (string argument in arguments)
        {
            if (string.Equals(argument, STOP_OPTION, StringComparison.OrdinalIgnoreCase))
            {
                return ProgramRole.Stop;
            }

            if (string.Equals(argument, START_OPTION, StringComparison.OrdinalIgnoreCase))
            {
                isStartRequested = true;
            }
        }

        return isStartRequested ? ProgramRole.Start : ProgramRole.Watcher;
    }

    public static bool IsResultShown(ReadOnlySpan<string> arguments)
    {
        foreach (string argument in arguments)
        {
            if (string.Equals(argument, SHOW_RESULT_OPTION, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What a player reads who started the program from the Start menu, or null when it did as asked.
    /// </summary>
    public static string? DescribeResult(ProgramRole role, SwitchResult result) => (role, result) switch
    {
        (ProgramRole.Start or ProgramRole.Stop, SwitchResult.Done) => null,
        (ProgramRole.Start, SwitchResult.AlreadySo) => "Better Saves is already running.",
        (ProgramRole.Stop, SwitchResult.AlreadySo) => "Better Saves is not running.",
        (ProgramRole.Start, SwitchResult.Failed) => "Better Saves could not start.\n\nInstall the helper again.",
        (ProgramRole.Stop, SwitchResult.Failed) => "Better Saves is still busy.\n\nIt turns itself off once it is done.",
        _ => throw new ArgumentOutOfRangeException(nameof(role), $"Not expected: {role} with {result}")
    };
}
