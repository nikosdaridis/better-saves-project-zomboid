using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BetterSaves.Tests.GameIntegration;

/// <summary>
/// Gives the mod its texts in one language as the game's own Translator does.
/// </summary>
internal sealed partial class GameTranslation(IReadOnlyDictionary<string, string> textMap)
{
    public const string TEXTS_FILE_NAME = "UI.json";
    public const string MOD_LIST_FILE_NAME = "Mod.json";
    public const string DESCRIPTION_KEY = "description";

    // In its list of mods the game breaks a line only at a space or at a tag, and this one draws nothing.
    // It measures only the ink of the letter before the tag, so an invisible letter has to stand there.
    public const string LINE_BREAK = "\u200b <LEFT> ";

    // The same as in BetterSavesText.lua.
    public const string KEY_START = "UI_BetterSaves_";

    private const char OPENING_MARK = '\u2039';
    private const char CLOSING_MARK = '\u203a';

    private const char PLACE_SIGN = '%';
    private const char FIRST_PLACE = '1';
    private const char LAST_PLACE = '9';

    private static readonly string TRANSLATIONS_DIRECTORY_PATH = Path.Combine(AppContext.BaseDirectory, "ModFiles", "42", "media", "lua", "shared", "Translate");

    /// <summary>
    /// The names of the game's own folders, such as DE and PTBR.
    /// </summary>
    public static IReadOnlyList<string> Languages { get; } =
        [.. Directory.EnumerateDirectories(TRANSLATIONS_DIRECTORY_PATH).Select(static directoryPath => Path.GetFileName(directoryPath)).Order(StringComparer.Ordinal)];

    public static GameTranslation Read(string language) => new(ReadFile(language, TEXTS_FILE_NAME));

    /// <summary>
    /// What players read about the mod in the game's list of mods.
    /// </summary>
    public static string ReadDescription(string language) =>
        ReadFile(language, MOD_LIST_FILE_NAME)[DESCRIPTION_KEY].Replace(LINE_BREAK, string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// In this language every text is the English one between two marks, so a word outside of them is one that the scripts never look up.
    /// </summary>
    public static GameTranslation CreateMarked() => new(ModTexts.EnglishTextMap.ToDictionary(
        static text => KEY_START + text.Key,
        static text => text.Key == ModTexts.RULE_KEY ? text.Value : $"{OPENING_MARK}{LoneSign().Replace(text.Value, "%%")}{CLOSING_MARK}"));

    /// <summary>
    /// Returns what stands outside the marks.
    /// </summary>
    public static string RemoveMarkedTexts(string text)
    {
        StringBuilder rest = new(text.Length);
        int depth = 0;

        foreach (char letter in text)
        {
            depth += letter == OPENING_MARK ? 1 : 0;

            if (depth == 0)
            {
                rest.Append(letter);
            }

            depth -= letter == CLOSING_MARK ? 1 : 0;
        }

        return rest.ToString();
    }

    [GeneratedRegex("%(?![1-9])")]
    private static partial Regex LoneSign();

    public static byte[] ReadBytes(string language, string fileName) => File.ReadAllBytes(Path.Combine(TRANSLATIONS_DIRECTORY_PATH, language, fileName));

    /// <summary>
    /// Fails for a file that would stop the game while it loads.
    /// </summary>
    public static Dictionary<string, string> ReadFile(string language, string fileName)
    {
        using JsonDocument document = JsonDocument.Parse(ReadBytes(language, fileName));
        Dictionary<string, string> textMap = [];

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            string text = property.Value.GetString() ?? throw new InvalidDataException($"{language}/{fileName} has no text for {property.Name}.");

            if (!textMap.TryAdd(property.Name, text))
            {
                throw new InvalidDataException($"{language}/{fileName} has {property.Name} twice.");
            }
        }

        return textMap;
    }

    public string? Find(string key, params ReadOnlySpan<string> arguments)
    {
        if (!textMap.TryGetValue(key, out string? text))
        {
            return null;
        }

        StringBuilder filledText = new(text.Length);

        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] != PLACE_SIGN)
            {
                filledText.Append(text[index]);
                continue;
            }

            index++;
            filledText.Append((index < text.Length ? text[index] : '\0') switch
            {
                PLACE_SIGN => PLACE_SIGN.ToString(),
                >= FIRST_PLACE and <= LAST_PLACE and char place => arguments[place - FIRST_PLACE],
                _ => throw new FormatException($"The game cannot fill in {key}: {text}")
            });
        }

        return filledText.ToString();
    }
}
