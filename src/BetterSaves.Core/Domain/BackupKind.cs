namespace BetterSaves.Domain;

/// <summary>
/// Why a backup was made.
/// </summary>
public enum BackupKind
{
    /// <summary>
    /// The backup interval had passed.
    /// </summary>
    Scheduled,

    /// <summary>
    /// The game saved on its own, such as on quitting to the main menu.
    /// </summary>
    GameSave,

    /// <summary>
    /// The save was unloaded holding changes no backup had yet.
    /// </summary>
    SessionEnd,

    /// <summary>
    /// The user asked for a backup.
    /// </summary>
    Manual,

    /// <summary>
    /// A safety copy, made right before a restore replaced the save.
    /// </summary>
    PreRestore
}

/// <summary>
/// How much of the game's state the copied files hold.
/// </summary>
public enum SaveCompleteness
{
    /// <summary>
    /// The mod confirmed the game had just written everything.
    /// </summary>
    FullSave,

    /// <summary>
    /// The files hold all but other mods' world data and statistics, written without stopping the game.
    /// </summary>
    Live,

    /// <summary>
    /// The files hold only the player, chunks and world meta the game hot-saved by itself.
    /// </summary>
    HotSave,

    /// <summary>
    /// The save was not loaded, so the files are what the game last left.
    /// </summary>
    Closed
}
