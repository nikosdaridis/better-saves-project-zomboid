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

public static class ProgramRoles
{
    public const string STOP_OPTION = "--stop";

    public const string START_OPTION = "--start";

    /// <summary>
    /// For the Start menu, where a program that answers nothing looks broken.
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
    /// What a player reads who started the program from the Start menu.
    /// </summary>
    public static string DescribeResult(ProgramRole role, bool hasWorked, bool startsWithWindows) => (role, hasWorked) switch
    {
        (ProgramRole.Start, true) => "Better Saves is on.\n\nIt backs up your games while you play.",
        (ProgramRole.Start, false) => "Better Saves could not start.\n\nInstall the helper again.",
        (ProgramRole.Stop, true) when startsWithWindows => "Better Saves is off.\n\nYour games get no backups until you start it again or restart your PC.",
        (ProgramRole.Stop, true) => "Better Saves is off.\n\nYour games get no backups until you start it again.",
        (ProgramRole.Stop, false) => "Better Saves is still busy.\n\nIt turns itself off once it is done.",
        _ => throw new ArgumentOutOfRangeException(nameof(role), $"Not expected: {role}")
    };
}
