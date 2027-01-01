using System.Collections.Concurrent;
using System.Globalization;

namespace BetterSaves.Tests.GameIntegration;

internal static class InstalledGame
{
    public const string GAME_DIRECTORY_ENVIRONMENT_VARIABLE = "ZOMBOID_GAME_DIRECTORY";

    private static readonly string DEFAULT_GAME_DIRECTORY_IN_PROGRAM_FILES = Path.Combine("Steam", "steamapps", "common", "ProjectZomboid");
    private static readonly string MOD_OPTIONS_SCRIPT_IN_GAME_DIRECTORY = Path.Combine("media", "lua", "client", "PZAPI", "ModOptions.lua");

    private static readonly string TRANSLATIONS_IN_GAME_DIRECTORY = Path.Combine("media", "lua", "shared", "Translate");
    private static readonly string FONTS_IN_GAME_DIRECTORY = Path.Combine("media", "fonts");
    private const string DEFAULT_LANGUAGE = "EN";
    private const string FONT_TABLE_FILE_NAME = "fonts.txt";
    private const string SMALL_FONT_NAME = "Small";
    private const string MEDIUM_FONT_NAME = "Medium";
    private const string FONT_NAME_LINE_START = "font ";
    private const string FONT_FILE_LINE_START = "fnt = ";

    private const string COMMON_LINE_START = "common ";
    private const string CHARACTER_LINE_START = "char ";
    private const string LINE_HEIGHT_KEY = "lineHeight";
    private const string CHARACTER_CODE_KEY = "id";
    private const string CHARACTER_ADVANCE_KEY = "xadvance";

    // The Chinese and Japanese fonts have thousands of letters, and many tests take the same ones.
    private static readonly ConcurrentDictionary<(string TextSize, string Language), GameFonts?> FONTS_BY_SIZE_AND_LANGUAGE_MAP = [];

    /// <summary>
    /// Its fonts have no folder of their own.
    /// </summary>
    public const string SMALLEST_TEXT_SIZE = "";

    /// <summary>
    /// Has less room for letters than any other common screen, since only a player would pick this text size there.
    /// </summary>
    public static readonly (string TextSize, int Width, int Height) NARROWEST_COMMON_SCREEN = ("4x", 1920, 1080);

    /// <summary>
    /// On all but the narrowest the game picks the text size by itself.
    /// </summary>
    public static readonly (string TextSize, int Width, int Height)[] COMMON_SCREENS =
        [(SMALLEST_TEXT_SIZE, 1280, 720), ("1x", 1920, 1080), ("2x", 2560, 1440), NARROWEST_COMMON_SCREEN];

    public static UserInterfaceScreen ReadScreen(string textSize, int width, int height, string language = DEFAULT_LANGUAGE) =>
        new(width, height, ReadFonts(textSize, language) ?? throw new InvalidOperationException("The game was not found."));

    public static UserInterfaceScreen ReadScreen((string TextSize, int Width, int Height) screen, string language) =>
        ReadScreen(screen.TextSize, screen.Width, screen.Height, language);

    /// <summary>
    /// Returns null when the game is not installed.
    /// </summary>
    public static string? FindModOptionsScriptPath()
    {
        string scriptFilePath = Path.Combine(FindGameDirectoryPath(), MOD_OPTIONS_SCRIPT_IN_GAME_DIRECTORY);

        return File.Exists(scriptFilePath) ? scriptFilePath : null;
    }

    /// <summary>
    /// The names of the folders with the game's own languages.
    /// </summary>
    public static List<string> ReadLanguages() =>
        [.. Directory.EnumerateDirectories(Path.Combine(FindGameDirectoryPath(), TRANSLATIONS_IN_GAME_DIRECTORY)).Select(static directoryPath => Path.GetFileName(directoryPath)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The text size is the smallest one or the name of a font folder, 1x to 4x, and null means the game is not installed.
    /// </summary>
    public static GameFonts? ReadFonts(string textSize, string language = DEFAULT_LANGUAGE) => FONTS_BY_SIZE_AND_LANGUAGE_MAP.GetOrAdd((textSize, language), static key =>
    {
        string fontsDirectoryPath = Path.Combine(FindGameDirectoryPath(), FONTS_IN_GAME_DIRECTORY);
        string? smallFontFilePath = FindFontFilePath(fontsDirectoryPath, SMALL_FONT_NAME, key.TextSize, key.Language);
        string? mediumFontFilePath = FindFontFilePath(fontsDirectoryPath, MEDIUM_FONT_NAME, key.TextSize, key.Language);

        return smallFontFilePath is null || mediumFontFilePath is null ? null : new GameFonts(ReadFont(smallFontFilePath), ReadFont(mediumFontFilePath));
    });

    /// <summary>
    /// Only some languages have fonts of their own, and the others take the ones of the default language.
    /// </summary>
    private static string? FindFontFilePath(string fontsDirectoryPath, string fontName, string textSize, string language)
    {
        string? fontFileName = ReadFontFileName(Path.Combine(fontsDirectoryPath, language, FONT_TABLE_FILE_NAME), fontName)
            ?? ReadFontFileName(Path.Combine(fontsDirectoryPath, DEFAULT_LANGUAGE, FONT_TABLE_FILE_NAME), fontName);

        if (fontFileName is null)
        {
            return null;
        }

        string[] directoryPaths =
        [
            Path.Combine(fontsDirectoryPath, language, textSize),
            Path.Combine(fontsDirectoryPath, language),
            Path.Combine(fontsDirectoryPath, DEFAULT_LANGUAGE, textSize),
            Path.Combine(fontsDirectoryPath, DEFAULT_LANGUAGE),
            fontsDirectoryPath
        ];
        return directoryPaths.Select(directoryPath => Path.Combine(directoryPath, fontFileName)).FirstOrDefault(File.Exists);
    }

    private static string? ReadFontFileName(string fontTableFilePath, string fontName)
    {
        if (!File.Exists(fontTableFilePath))
        {
            return null;
        }

        return File.ReadLines(fontTableFilePath)
            .SkipWhile(line => line.Trim() != FONT_NAME_LINE_START + fontName)
            .Select(static line => line.Trim().TrimEnd(','))
            .FirstOrDefault(static line => line.StartsWith(FONT_FILE_LINE_START, StringComparison.Ordinal))?[FONT_FILE_LINE_START.Length..];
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
