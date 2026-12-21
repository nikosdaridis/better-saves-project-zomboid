using System.Globalization;

namespace BetterSaves.Tests.GameIntegration;

internal static class InstalledGame
{
    public const string GAME_DIRECTORY_ENVIRONMENT_VARIABLE = "ZOMBOID_GAME_DIRECTORY";

    private static readonly string DEFAULT_GAME_DIRECTORY_IN_PROGRAM_FILES = Path.Combine("Steam", "steamapps", "common", "ProjectZomboid");
    private static readonly string MOD_OPTIONS_SCRIPT_IN_GAME_DIRECTORY = Path.Combine("media", "lua", "client", "PZAPI", "ModOptions.lua");

    private static readonly string FONTS_IN_GAME_DIRECTORY = Path.Combine("media", "fonts", "EN");
    private const string SMALL_FONT_FILE_NAME = "zomboidSmall.fnt";
    private const string MEDIUM_FONT_FILE_NAME = "zomboidMedium.fnt";

    private const string COMMON_LINE_START = "common ";
    private const string CHARACTER_LINE_START = "char ";
    private const string LINE_HEIGHT_KEY = "lineHeight";
    private const string CHARACTER_CODE_KEY = "id";
    private const string CHARACTER_ADVANCE_KEY = "xadvance";

    /// <summary>
    /// Returns null when the game is not installed.
    /// </summary>
    public static string? FindModOptionsScriptPath()
    {
        string scriptFilePath = Path.Combine(FindGameDirectoryPath(), MOD_OPTIONS_SCRIPT_IN_GAME_DIRECTORY);

        return File.Exists(scriptFilePath) ? scriptFilePath : null;
    }

    /// <summary>
    /// The text size is the name of a font folder, 1x to 4x, and null means the game is not installed.
    /// </summary>
    public static GameFonts? ReadFonts(string textSize)
    {
        string fontsDirectoryPath = Path.Combine(FindGameDirectoryPath(), FONTS_IN_GAME_DIRECTORY, textSize);
        string smallFontFilePath = Path.Combine(fontsDirectoryPath, SMALL_FONT_FILE_NAME);
        string mediumFontFilePath = Path.Combine(fontsDirectoryPath, MEDIUM_FONT_FILE_NAME);
        if (!File.Exists(smallFontFilePath) || !File.Exists(mediumFontFilePath))
        {
            return null;
        }

        return new GameFonts(ReadFont(smallFontFilePath), ReadFont(mediumFontFilePath));
    }

    private static string FindGameDirectoryPath()
    {
        string? namedGameDirectoryPath = Environment.GetEnvironmentVariable(GAME_DIRECTORY_ENVIRONMENT_VARIABLE);

        return string.IsNullOrWhiteSpace(namedGameDirectoryPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), DEFAULT_GAME_DIRECTORY_IN_PROGRAM_FILES)
            : namedGameDirectoryPath;
    }

    private static FontMetrics ReadFont(string fontFilePath)
    {
        int lineHeight = 0;
        Dictionary<int, int> characterWidthMap = [];
        foreach (string line in File.ReadLines(fontFilePath))
        {
            if (line.StartsWith(COMMON_LINE_START, StringComparison.Ordinal))
            {
                lineHeight = ReadFontValue(line, LINE_HEIGHT_KEY);
            }
            else if (line.StartsWith(CHARACTER_LINE_START, StringComparison.Ordinal))
            {
                characterWidthMap[ReadFontValue(line, CHARACTER_CODE_KEY)] = ReadFontValue(line, CHARACTER_ADVANCE_KEY);
            }
        }

        return new FontMetrics(lineHeight, characterWidthMap);
    }

    private static int ReadFontValue(string line, string key)
    {
        string namePart = " " + key + "=";
        int nameIndex = line.IndexOf(namePart, StringComparison.Ordinal);
        if (nameIndex < 0)
        {
            throw new InvalidDataException($"The font line has no {key}: {line}");
        }

        ReadOnlySpan<char> rest = line.AsSpan(nameIndex + namePart.Length);
        int valueEnd = rest.IndexOf(' ');
        return int.Parse(valueEnd < 0 ? rest : rest[..valueEnd], CultureInfo.InvariantCulture);
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class InstalledGameFactAttribute : FactAttribute
{
    public InstalledGameFactAttribute()
    {
        if (InstalledGame.FindModOptionsScriptPath() is null)
        {
            Skip = $"Project Zomboid was not found. Set {InstalledGame.GAME_DIRECTORY_ENVIRONMENT_VARIABLE} to its folder to run this test.";
        }
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class InstalledGameTheoryAttribute : TheoryAttribute
{
    public InstalledGameTheoryAttribute()
    {
        if (InstalledGame.FindModOptionsScriptPath() is null)
        {
            Skip = $"Project Zomboid was not found. Set {InstalledGame.GAME_DIRECTORY_ENVIRONMENT_VARIABLE} to its folder to run this test.";
        }
    }
}
