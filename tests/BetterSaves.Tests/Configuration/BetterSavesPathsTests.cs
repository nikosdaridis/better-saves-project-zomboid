using BetterSaves.Configuration;

namespace BetterSaves.Tests.Configuration;

public sealed class BetterSavesPathsTests : IDisposable
{
    private const string PROGRAM_DIRECTORY_NAME = "Programs";
    private const string DEFAULT_HOME_DIRECTORY_NAME = "DefaultHome";
    private const string OVERRIDE_DIRECTORY_NAME = "Elsewhere";
    private const string HOME_DIRECTORY_NAME_IN_PROFILE = "BetterSaves";
    private const string ZOMBOID_DIRECTORY_NAME = "Zomboid";
    private const string MOD_STORAGE_DIRECTORY_NAME = "mod_storage";
    private const string MOD_STORAGE_NAME = "bettersaves";
    private const string MOD_CHANNEL_DIRECTORY_NAME = "BetterSaves";
    private const string MOD_INFO_FILE_NAME = "mod.info";
    private const string MOD_ID_PREFIX = "id=";

    private readonly TestWorkspace _workspace = new();
    private readonly string _programDirectoryPath;
    private readonly string _defaultHomeDirectoryPath;

    public BetterSavesPathsTests()
    {
        _programDirectoryPath = Path.Combine(_workspace.RootPath, PROGRAM_DIRECTORY_NAME);
        _defaultHomeDirectoryPath = Path.Combine(_workspace.RootPath, DEFAULT_HOME_DIRECTORY_NAME);

        Directory.CreateDirectory(_programDirectoryPath);
    }

    private string ProgramDirectoryPathAsTheRuntimeGivesIt => _programDirectoryPath + Path.DirectorySeparatorChar;

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void ProgramsInAFolderOfTheirOwnKeepTheirDataInTheDefaultHomeFolder()
    {
        string homeDirectoryPath = BetterSavesPaths.ResolveHomeDirectoryPath(overridePath: null, ProgramDirectoryPathAsTheRuntimeGivesIt, _defaultHomeDirectoryPath);

        Assert.Equal(_defaultHomeDirectoryPath, homeDirectoryPath);
        Assert.False(Directory.Exists(_defaultHomeDirectoryPath));
    }

    [Fact]
    public void AFolderThatHoldsTheSettingsNextToTheProgramsStaysTheHomeFolder()
    {
        WriteSettingsNextToThePrograms();

        string homeDirectoryPath = BetterSavesPaths.ResolveHomeDirectoryPath(overridePath: null, ProgramDirectoryPathAsTheRuntimeGivesIt, _defaultHomeDirectoryPath);

        Assert.Equal(_programDirectoryPath, homeDirectoryPath);
    }

    [Fact]
    public void TheEnvironmentVariableNamesTheHomeFolderBeforeAnyOtherRule()
    {
        string overridePath = Path.Combine(_workspace.RootPath, OVERRIDE_DIRECTORY_NAME);
        WriteSettingsNextToThePrograms();

        string homeDirectoryPath = BetterSavesPaths.ResolveHomeDirectoryPath(overridePath, ProgramDirectoryPathAsTheRuntimeGivesIt, _defaultHomeDirectoryPath);

        Assert.Equal(overridePath, homeDirectoryPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEnvironmentVariableWithoutAPathInItNamesNothing(string overridePath)
    {
        string homeDirectoryPath = BetterSavesPaths.ResolveHomeDirectoryPath(overridePath, ProgramDirectoryPathAsTheRuntimeGivesIt, _defaultHomeDirectoryPath);

        Assert.Equal(_defaultHomeDirectoryPath, homeDirectoryPath);
    }

    [Fact]
    public void TheDefaultHomeFolderIsTheOneInTheProfileThatEarlierVersionsSetThemselvesUpIn() =>
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), HOME_DIRECTORY_NAME_IN_PROFILE),
            BetterSavesPaths.DefaultHomeDirectoryPath);

    [Fact]
    public void TheModStorageIsTheFolderTheGameNamesAfterTheModsIdInLowerCase()
    {
        string zomboidUserPath = Path.Combine(_workspace.RootPath, ZOMBOID_DIRECTORY_NAME);

        BetterSavesPaths paths = BetterSavesPaths.Resolve(_defaultHomeDirectoryPath, new BetterSavesOptions { ZomboidUserPath = zomboidUserPath });

        string modIdLine = File.ReadLines(Path.Combine(AppContext.BaseDirectory, MOD_INFO_FILE_NAME)).Single(static line => line.StartsWith(MOD_ID_PREFIX, StringComparison.Ordinal));

        Assert.Equal(MOD_STORAGE_NAME, modIdLine[MOD_ID_PREFIX.Length..].ToLowerInvariant());
        Assert.Equal(Path.Combine(zomboidUserPath, MOD_STORAGE_DIRECTORY_NAME), paths.ModStorageRootPath);
        Assert.Equal(Path.Combine(zomboidUserPath, MOD_STORAGE_DIRECTORY_NAME, MOD_STORAGE_NAME, MOD_CHANNEL_DIRECTORY_NAME), paths.ModStorageChannelDirectoryPath);
        Assert.Equal(MOD_CHANNEL_DIRECTORY_NAME, Path.GetFileName(paths.ModChannelDirectoryPath));
    }

    private void WriteSettingsNextToThePrograms() =>
        BetterSavesOptionsStore.Save(BetterSavesPaths.GetConfigurationFilePath(_programDirectoryPath), new BetterSavesOptions());
}
