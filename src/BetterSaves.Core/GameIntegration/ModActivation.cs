using System.Text.RegularExpressions;

namespace BetterSaves.GameIntegration;

public enum ModActivationResult
{
    /// <summary>
    /// The mod was added, and the list as it was is kept next to it.
    /// </summary>
    Added,

    /// <summary>
    /// The list already named the mod, so nothing changed.
    /// </summary>
    AlreadyActive,

    /// <summary>
    /// The file is missing or not laid out as expected, so nothing changed.
    /// </summary>
    ModListNotRecognised
}

public static partial class ModActivation
{
    /// <summary>
    /// Must match the id in the mod's <c>mod.info</c>.
    /// </summary>
    public const string MOD_ID = "BetterSaves";

    public const string MOD_LIST_FILE_NAME = "mods.txt";

    private const string BACKUP_FILE_SUFFIX = ".before-better-saves";
    private const string MODS_BLOCK_NAME = "mods";
    private const string BLOCK_END = "}";
    private const string DEFAULT_INDENTATION = "    ";
    private const string WINDOWS_LINE_ENDING = "\r\n";
    private const string UNIX_LINE_ENDING = "\n";

    public static ModActivationResult Activate(string modListFilePath)
    {
        if (!File.Exists(modListFilePath))
        {
            return ModActivationResult.ModListNotRecognised;
        }

        string originalText = File.ReadAllText(modListFilePath);
        string lineEnding = originalText.Contains(WINDOWS_LINE_ENDING, StringComparison.Ordinal) ? WINDOWS_LINE_ENDING : UNIX_LINE_ENDING;
        List<string> lines = [.. originalText.Split(lineEnding)];

        int modsBlockIndex = lines.FindIndex(static line => line.Trim() == MODS_BLOCK_NAME);
        int blockEndIndex = modsBlockIndex < 0 ? -1 : lines.FindIndex(modsBlockIndex, static line => line.Trim() == BLOCK_END);

        if (blockEndIndex < 0)
        {
            return ModActivationResult.ModListNotRecognised;
        }

        string indentation = DEFAULT_INDENTATION;

        for (int lineIndex = modsBlockIndex + 1; lineIndex < blockEndIndex; lineIndex++)
        {
            Match modLineMatch = ModLinePattern().Match(lines[lineIndex]);

            if (!modLineMatch.Success)
            {
                continue;
            }

            if (string.Equals(modLineMatch.Groups["id"].Value, MOD_ID, StringComparison.OrdinalIgnoreCase))
            {
                return ModActivationResult.AlreadyActive;
            }

            indentation = modLineMatch.Groups["indent"].Value;
        }

        lines.Insert(blockEndIndex, $"{indentation}mod = {MOD_ID},");

        File.Copy(modListFilePath, modListFilePath + BACKUP_FILE_SUFFIX, overwrite: true);
        File.WriteAllText(modListFilePath, string.Join(lineEnding, lines));

        return ModActivationResult.Added;
    }

    // Older game versions put a backslash in front of the id.
    [GeneratedRegex(@"^(?<indent>\s*)mod\s*=\s*\\?(?<id>[^,\s]+)\s*,?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ModLinePattern();
}
