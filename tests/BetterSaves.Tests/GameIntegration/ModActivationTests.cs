using BetterSaves.GameIntegration;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModActivationTests
{
    private const string MOD_LIST_WITH_TWO_MODS = "VERSION = 1,\r\n\r\nmods\r\n{\r\n    mod = AutoMechanics,\r\n    mod = CleanUI,\r\n}\r\n\r\nmaps\r\n{\r\n    map = Muldraugh, KY,\r\n}\r\n";
    private const string MOD_LIST_WITH_THE_MOD_ADDED = "VERSION = 1,\r\n\r\nmods\r\n{\r\n    mod = AutoMechanics,\r\n    mod = CleanUI,\r\n    mod = BetterSaves,\r\n}\r\n\r\nmaps\r\n{\r\n    map = Muldraugh, KY,\r\n}\r\n";
    private const string BACKUP_FILE_SUFFIX = ".before-better-saves";

    [Fact]
    public void TheModIsAddedAtTheEndOfTheModsBlockAndTheOldListIsKept()
    {
        using TestWorkspace workspace = new();
        string modListFilePath = workspace.WriteSaveFile(ModActivation.MOD_LIST_FILE_NAME, System.Text.Encoding.UTF8.GetBytes(MOD_LIST_WITH_TWO_MODS));

        ModActivationResult result = ModActivation.Activate(modListFilePath);

        Assert.Equal(ModActivationResult.Added, result);
        Assert.Equal(MOD_LIST_WITH_THE_MOD_ADDED, File.ReadAllText(modListFilePath));
        Assert.Equal(MOD_LIST_WITH_TWO_MODS, File.ReadAllText(modListFilePath + BACKUP_FILE_SUFFIX));
    }

    [Fact]
    public void AddingTwiceChangesNothingTheSecondTime()
    {
        using TestWorkspace workspace = new();
        string modListFilePath = workspace.WriteSaveFile(ModActivation.MOD_LIST_FILE_NAME, System.Text.Encoding.UTF8.GetBytes(MOD_LIST_WITH_TWO_MODS));
        ModActivation.Activate(modListFilePath);

        ModActivationResult result = ModActivation.Activate(modListFilePath);

        Assert.Equal(ModActivationResult.AlreadyActive, result);
        Assert.Equal(MOD_LIST_WITH_THE_MOD_ADDED, File.ReadAllText(modListFilePath));
    }

    [Fact]
    public void UnixLineEndingsAndAnEmptyModsBlockAreKept()
    {
        using TestWorkspace workspace = new();
        string modListFilePath = workspace.WriteSaveFile(ModActivation.MOD_LIST_FILE_NAME, System.Text.Encoding.UTF8.GetBytes("VERSION = 1,\n\nmods\n{\n}\n"));

        ModActivationResult result = ModActivation.Activate(modListFilePath);

        Assert.Equal(ModActivationResult.Added, result);
        Assert.Equal("VERSION = 1,\n\nmods\n{\n    mod = BetterSaves,\n}\n", File.ReadAllText(modListFilePath));
    }

    [Theory]
    [InlineData("VERSION = 1,\r\n")]
    [InlineData("mods\r\n{\r\n    mod = CleanUI,\r\n")]
    [InlineData("")]
    public void AFileThatIsNotAModListIsLeftAlone(string content)
    {
        using TestWorkspace workspace = new();
        string modListFilePath = workspace.WriteSaveFile(ModActivation.MOD_LIST_FILE_NAME, System.Text.Encoding.UTF8.GetBytes(content));

        ModActivationResult result = ModActivation.Activate(modListFilePath);

        Assert.Equal(ModActivationResult.ModListNotRecognised, result);
        Assert.Equal(content, File.ReadAllText(modListFilePath));
        Assert.False(File.Exists(modListFilePath + BACKUP_FILE_SUFFIX));
    }

    [Fact]
    public void AMissingFileIsNotCreated()
    {
        using TestWorkspace workspace = new();
        string modListFilePath = Path.Combine(workspace.SaveDirectoryPath, ModActivation.MOD_LIST_FILE_NAME);

        Assert.Equal(ModActivationResult.ModListNotRecognised, ModActivation.Activate(modListFilePath));
        Assert.False(File.Exists(modListFilePath));
    }
}
