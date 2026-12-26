using System.Text;
using BetterSaves.Updating;

namespace BetterSaves.Tests.Installation;

public sealed class PlayerTextTests
{
    private const string TEXT_DIRECTORY_NAME = "PlayerTexts";
    private const string WORKSHOP_FILE_NAME = "workshop.txt";
    private const string README_FILE_NAME = "README.md";
    private const string TITLE_KEY = "title=";
    private const string DESCRIPTION_KEY = "description=";
    private const string FIRST_PUBLIC_VERSION = "1.0.0";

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
    public void TheDownloadLeadsStraightToTheInstallerOfTheFirstPublicRelease(string fileName)
    {
        string text = File.ReadAllText(GetTextFilePath(fileName));

        Assert.Contains($"{HelperUpdater.RELEASES_ADDRESS}/v{FIRST_PUBLIC_VERSION}/{HelperUpdater.INSTALLER_FILE_NAME}", text, StringComparison.Ordinal);
    }

    private static IEnumerable<string> ReadValues(string key) =>
        File.ReadLines(GetTextFilePath(WORKSHOP_FILE_NAME))
            .Where(line => line.StartsWith(key, StringComparison.Ordinal))
            .Select(line => line[key.Length..]);

    private static string GetTextFilePath(string fileName) => Path.Combine(AppContext.BaseDirectory, TEXT_DIRECTORY_NAME, fileName);
}
