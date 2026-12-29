using System.Text;
using System.Text.RegularExpressions;
using BetterSaves.Updating;

namespace BetterSaves.Tests.Installation;

public sealed partial class PlayerTextTests
{
    private const string TEXT_DIRECTORY_NAME = "PlayerTexts";
    private const string WORKSHOP_FILE_NAME = "workshop.txt";
    private const string README_FILE_NAME = "README.md";
    private const string TITLE_KEY = "title=";
    private const string DESCRIPTION_KEY = "description=";
    private const string END_OF_TRANSLATED_TITLE = "\n\n";
    private const string LINKED_VERSION = "1.0.1";
    private const string PICTURES_ADDRESS = "https://raw.githubusercontent.com/nikosdaridis/better-saves-project-zomboid/main/assets/";

    // Steam cuts or refuses what is longer.
    private const int MAXIMUM_TITLE_BYTES = 128;
    private const int MAXIMUM_DESCRIPTION_BYTES = 8000;

    // The game's uploader puts these lines below the description.
    private const string LINES_OF_THE_UPLOADER = "\n\nWorkshop ID: 9999999999\nMod ID: BetterSaves";

    [Fact]
    public void SteamTakesTheWholeWorkshopText()
    {
        string title = Assert.Single(ReadValues(TITLE_KEY));
        string description = string.Join('\n', ReadValues(DESCRIPTION_KEY));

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

    [Theory]
    [InlineData("brazilian-portuguese.txt")]
    [InlineData("russian.txt")]
    [InlineData("simplified-chinese.txt")]
    [InlineData("spanish.txt")]
    public void ATranslatedPageHasThePartsAndLinksOfTheEnglishOne(string fileName)
    {
        string text = File.ReadAllText(GetTextFilePath(fileName)).TrimEnd('\n');
        int titleLength = text.IndexOf(END_OF_TRANSLATED_TITLE, StringComparison.Ordinal);
        string title = text[..titleLength];
        string description = text[(titleLength + END_OF_TRANSLATED_TITLE.Length)..];

        Assert.InRange(Encoding.UTF8.GetByteCount(title), 1, MAXIMUM_TITLE_BYTES);
        Assert.InRange(Encoding.UTF8.GetByteCount(description), 1, MAXIMUM_DESCRIPTION_BYTES);
        Assert.Equal(ReadTags(string.Join('\n', ReadValues(DESCRIPTION_KEY))), ReadTags(description));
    }

    private static IEnumerable<string> ReadTags(string description) => SteamTag().Matches(description).Select(tag => tag.Value);

    [Theory]
    [InlineData(WORKSHOP_FILE_NAME)]
    [InlineData("brazilian-portuguese.txt")]
    [InlineData("russian.txt")]
    [InlineData("simplified-chinese.txt")]
    [InlineData("spanish.txt")]
    public void ThePictureOnThePageIsAFileOfThisRepository(string fileName)
    {
        Match picture = Assert.Single(SteamPicture().Matches(File.ReadAllText(GetTextFilePath(fileName))));
        string address = picture.Groups[1].Value;

        Assert.StartsWith(PICTURES_ADDRESS, address, StringComparison.Ordinal);
        Assert.True(File.Exists(GetTextFilePath(address[PICTURES_ADDRESS.Length..])), $"{address} is not in assets.");
    }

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
