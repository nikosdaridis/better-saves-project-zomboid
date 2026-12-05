namespace BetterSaves.Domain;

/// <summary>
/// Names one save by its game mode folder under <c>Saves</c>, such as <c>Sandbox</c>, and its save folder.
/// </summary>
public readonly record struct SaveIdentity(string GameMode, string SaveName)
{
    private const char DISPLAY_SEPARATOR = '/';
    private const string CURRENT_DIRECTORY_NAME = ".";
    private const string PARENT_DIRECTORY_NAME = "..";

    private static readonly char[] SEPARATOR_CHARACTERS = ['/', '\\'];

    /// <summary>
    /// Refuses anything but plain folder names.
    /// </summary>
    public static bool TryCreate(string? gameMode, string? saveName, out SaveIdentity identity)
    {
        if (gameMode is not null && saveName is not null && IsPlainFolderName(gameMode) && IsPlainFolderName(saveName))
        {
            identity = new SaveIdentity(gameMode, saveName);
            return true;
        }

        identity = default;
        return false;
    }

    /// <summary>
    /// Reads <c>GameMode/SaveName</c> or <c>GameMode\SaveName</c>.
    /// </summary>
    public static bool TryParse(string? text, out SaveIdentity identity)
    {
        identity = default;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmedText = text.Trim();
        int separatorIndex = trimmedText.IndexOfAny(SEPARATOR_CHARACTERS);

        return separatorIndex > 0
            && TryCreate(trimmedText[..separatorIndex], trimmedText[(separatorIndex + 1)..], out identity);
    }

    // Windows folder names ignore case, so the two names do too.
    public bool Equals(SaveIdentity other) =>
        string.Equals(GameMode, other.GameMode, StringComparison.OrdinalIgnoreCase)
        && string.Equals(SaveName, other.SaveName, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.OrdinalIgnoreCase.GetHashCode(GameMode ?? string.Empty),
        StringComparer.OrdinalIgnoreCase.GetHashCode(SaveName ?? string.Empty));

    public override string ToString() => $"{GameMode}{DISPLAY_SEPARATOR}{SaveName}";

    private static bool IsPlainFolderName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name != CURRENT_DIRECTORY_NAME
        && name != PARENT_DIRECTORY_NAME
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
