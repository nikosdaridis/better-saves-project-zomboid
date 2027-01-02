using System.Text;
using System.Text.RegularExpressions;
using BetterSaves.Tests.GameIntegration;
using BetterSaves.Updating;

namespace BetterSaves.Tests.Installation;

public sealed partial class PlayerTextTests
{
    private const string TEXT_DIRECTORY_NAME = "PlayerTexts";
    private const string TEXT_FILE_PATTERN = "*.txt";
    private const string WORKSHOP_FILE_NAME = "workshop.txt";
    private const string README_FILE_NAME = "README.md";
    private const string TITLE_KEY = "title=";
    private const string DESCRIPTION_KEY = "description=";
    private const string END_OF_TRANSLATED_TITLE = "\n\n";
    private const string LINKED_VERSION = "1.0.5";
    private const string PICTURES_ADDRESS = "https://raw.githubusercontent.com/nikosdaridis/better-saves-project-zomboid/main/assets/";
    private const string STUDIO_LINE_START = "Thanks to The Indie Stone for creating ";
    private const string PICTURE_LINE_START = "[img]";
    private const string TWO_SPACES = "  ";

    // Steam cuts or refuses what is longer.
    private const int MAXIMUM_TITLE_BYTES = 128;
    private const int MAXIMUM_DESCRIPTION_BYTES = 8000;

    // The game's uploader puts these lines below the description.
    private const string LINES_OF_THE_UPLOADER = "\n\nWorkshop ID: 9999999999\nMod ID: BetterSaves";

    private static readonly string[] BUTTONS_ON_A_PAGE = ["DEATH_BUTTON", "BACK_UP_NOW", "REPORT_PROBLEM", "DELETE_NOW"];

    // The game does not have the languages without a folder, so the mod is in English there.
    private static readonly Dictionary<string, string?> GAME_LANGUAGE_BY_PAGE_MAP = new(StringComparer.Ordinal)
    {
        ["brazilian-portuguese.txt"] = "PTBR",
        ["bulgarian.txt"] = null,
        ["czech.txt"] = "CS",
        ["danish.txt"] = "DA",
        ["dutch.txt"] = "NL",
        ["finnish.txt"] = "FI",
        ["french.txt"] = "FR",
        ["german.txt"] = "DE",
        ["greek.txt"] = null,
        ["hungarian.txt"] = "HU",
        ["indonesian.txt"] = "ID",
        ["italian.txt"] = "IT",
        ["japanese.txt"] = "JP",
        ["korean.txt"] = "KO",
        ["latin-american-spanish.txt"] = "ES_MX",
        ["malay.txt"] = null,
        ["norwegian.txt"] = "NO",
        ["polish.txt"] = "PL",
        ["portuguese.txt"] = "PT",
        ["romanian.txt"] = "RO",
        ["russian.txt"] = "RU",
        ["simplified-chinese.txt"] = "CN",
        ["spanish.txt"] = "ES",
        ["swedish.txt"] = null,
        ["thai.txt"] = "TH",
        ["traditional-chinese.txt"] = "CH",
        ["turkish.txt"] = "TR",
        ["ukrainian.txt"] = "UA",
        ["vietnamese.txt"] = null
    };

    public static TheoryData<string> TranslatedPages => new(GAME_LANGUAGE_BY_PAGE_MAP.Keys);

    public static TheoryData<string> Pages => new(GAME_LANGUAGE_BY_PAGE_MAP.Keys.Prepend(WORKSHOP_FILE_NAME));

    [Fact]
    public void SteamTakesTheWholeWorkshopText()
    {
        (string title, string description) = ReadPage(WORKSHOP_FILE_NAME);

        Assert.InRange(Encoding.UTF8.GetByteCount(title), 1, MAXIMUM_TITLE_BYTES);
        Assert.NotEmpty(description);
        Assert.InRange(Encoding.UTF8.GetByteCount(description + LINES_OF_THE_UPLOADER), 1, MAXIMUM_DESCRIPTION_BYTES);
    }

    [Theory]
    [InlineData(WORKSHOP_FILE_NAME)]
    [InlineData(README_FILE_NAME)]
    public void TheDownloadLeadsStraightToTheInstaller(string fileName)
    {
        string text = File.ReadAllText(GetTextFilePath(fileName));

        Assert.Contains($"{HelperUpdater.RELEASES_ADDRESS}/v{LINKED_VERSION}/{HelperUpdater.INSTALLER_FILE_NAME}", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryTranslatedPageIsKnownHere() => Assert.Equal(
        GAME_LANGUAGE_BY_PAGE_MAP.Keys.Order(StringComparer.Ordinal),
        Directory.EnumerateFiles(GetTextFilePath(string.Empty), TEXT_FILE_PATTERN)
            .Select(static filePath => Path.GetFileName(filePath))
            .Where(static fileName => fileName != WORKSHOP_FILE_NAME)
            .Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(TranslatedPages))]
    public void ATranslatedPageHasThePartsAndLinksOfTheEnglishOne(string fileName)
    {
        (string title, string description) = ReadPage(fileName);

        Assert.StartsWith("Better Saves", title, StringComparison.Ordinal);
        Assert.InRange(Encoding.UTF8.GetByteCount(title), 1, MAXIMUM_TITLE_BYTES);
        Assert.InRange(Encoding.UTF8.GetByteCount(description), 1, MAXIMUM_DESCRIPTION_BYTES);
        Assert.Equal(ReadTags(ReadPage(WORKSHOP_FILE_NAME).Description), ReadTags(description));
    }

    [Theory]
    [MemberData(nameof(TranslatedPages))]
    public void OnlyTheStudiosLineAndThePictureStayAsInEnglish(string fileName)
    {
        IEnumerable<string> sameLines = ReadPage(fileName).Description.Split('\n')
            .Intersect(ReadPage(WORKSHOP_FILE_NAME).Description.Split('\n'), StringComparer.Ordinal)
            .Where(static line => SteamTag().Replace(line, string.Empty).Length > 0);

        Assert.Collection(
            sameLines,
            static line => Assert.StartsWith(STUDIO_LINE_START, line, StringComparison.Ordinal),
            static line => Assert.StartsWith(PICTURE_LINE_START, line, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void APageCallsTheButtonsAsTheModDoes(string fileName)
    {
        string description = ReadPage(fileName).Description;
        string? language = GAME_LANGUAGE_BY_PAGE_MAP.GetValueOrDefault(fileName);
        Dictionary<string, string>? textMap = language is null ? null : GameTranslation.ReadFile(language, GameTranslation.TEXTS_FILE_NAME);

        Assert.All(BUTTONS_ON_A_PAGE, button => Assert.Contains(
            $"[b]{(textMap is null ? ModTexts.EnglishTextMap[button] : textMap[GameTranslation.KEY_START + button])}[/b]", description, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void NoLineOfAPageHasASpaceTooMany(string fileName) => Assert.All(ReadPage(fileName).Description.Split('\n'), static line =>
    {
        Assert.Equal(line.Trim(), line);
        Assert.DoesNotContain(TWO_SPACES, line, StringComparison.Ordinal);
    });

    [Theory]
    [MemberData(nameof(Pages))]
    public void ThePictureOnThePageIsAFileOfThisRepository(string fileName)
    {
        Match picture = Assert.Single(SteamPicture().Matches(ReadPage(fileName).Description));
        string address = picture.Groups[1].Value;

        Assert.StartsWith(PICTURES_ADDRESS, address, StringComparison.Ordinal);
        Assert.True(File.Exists(GetTextFilePath(address[PICTURES_ADDRESS.Length..])), $"{address} is not in assets.");
    }

    private static (string Title, string Description) ReadPage(string fileName)
    {
        if (fileName == WORKSHOP_FILE_NAME)
        {
            return (Assert.Single(ReadValues(TITLE_KEY)), string.Join('\n', ReadValues(DESCRIPTION_KEY)));
        }

        string text = File.ReadAllText(GetTextFilePath(fileName)).TrimEnd('\n');
        int titleLength = text.IndexOf(END_OF_TRANSLATED_TITLE, StringComparison.Ordinal);
        return (text[..titleLength], text[(titleLength + END_OF_TRANSLATED_TITLE.Length)..]);
    }

    private static IEnumerable<string> ReadTags(string description) => SteamTag().Matches(description).Select(static tag => tag.Value);

    [GeneratedRegex(@"\[img\](.+?)\[/img\]")]
    private static partial Regex SteamPicture();

    [GeneratedRegex(@"\[/?[a-z0-9*]+(?:=[^\]]*)?\]")]
    private static partial Regex SteamTag();

    private static IEnumerable<string> ReadValues(string key) =>
        File.ReadLines(GetTextFilePath(WORKSHOP_FILE_NAME))
            .Where(line => line.StartsWith(key, StringComparison.Ordinal))
            .Select(line => line[key.Length..]);

    private static string GetTextFilePath(string fileName) => Path.Combine(AppContext.BaseDirectory, TEXT_DIRECTORY_NAME, fileName);
}
