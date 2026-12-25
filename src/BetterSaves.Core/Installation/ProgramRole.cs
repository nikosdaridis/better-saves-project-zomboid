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
}
