using BetterSaves.Configuration;

namespace BetterSaves.Tests.Configuration;

public sealed class BetterSavesOptionsTests
{
    [Fact]
    public void TheDefaultsAreEveryMinuteTheNewestFiftyAndOneADayForAWeek()
    {
        BetterSavesOptions options = new();

        Assert.Equal(60, options.BackupIntervalSeconds);
        Assert.Equal(TimeSpan.FromMinutes(1), options.BackupInterval);
        Assert.Equal(50, options.MaxBackupCount);
        Assert.Equal(7, options.DailyBackupCount);
        Assert.True(options.DeleteBackupsOfDeletedGames);
        Assert.Equal(0, options.ModSettingsRevision);
        Assert.Equal(["Multiplayer"], options.ExcludedGameModes);
    }

    [Fact]
    public void SavingReplacesTheFileInOneStepAndLeavesNothingBehind()
    {
        using TestWorkspace workspace = new();
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);
        BetterSavesOptionsStore.Save(configurationFilePath, new BetterSavesOptions { BackupRootPath = @"D:\Backups" });

        BetterSavesOptionsStore.Save(configurationFilePath, new BetterSavesOptions { BackupRootPath = @"D:\Backups", BackupIntervalSeconds = 90, ModSettingsRevision = 42 });
        BetterSavesOptions loadedOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);

        Assert.Equal(90, loadedOptions.BackupIntervalSeconds);
        Assert.Equal(TimeSpan.FromSeconds(90), loadedOptions.BackupInterval);
        Assert.Equal(42, loadedOptions.ModSettingsRevision);
        Assert.Equal(@"D:\Backups", loadedOptions.BackupRootPath);
        Assert.Equal([BetterSavesPaths.CONFIGURATION_FILE_NAME], Directory.EnumerateFiles(workspace.HomePath).Select(Path.GetFileName));
    }

    [Fact]
    public void SettingsThatCannotBeWrittenLeaveTheFileAsItIsAndNothingBesideIt()
    {
        using TestWorkspace workspace = new();
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);
        BetterSavesOptionsStore.Save(configurationFilePath, new BetterSavesOptions { BackupIntervalSeconds = 90 });
        string savedText = File.ReadAllText(configurationFilePath);

        using (new FileStream(configurationFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception? problem = Record.Exception(() => BetterSavesOptionsStore.Save(configurationFilePath, new BetterSavesOptions()));

            Assert.True(problem is IOException or UnauthorizedAccessException, $"Not expected: {problem}");
        }

        Assert.Equal(savedText, File.ReadAllText(configurationFilePath));
        Assert.Equal([BetterSavesPaths.CONFIGURATION_FILE_NAME], Directory.EnumerateFiles(workspace.HomePath).Select(Path.GetFileName));
    }

    [Fact]
    public void ASettingsFileIsCreatedWithTheDefaultsAndReadBack()
    {
        using TestWorkspace workspace = new();
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);

        BetterSavesOptions createdOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);
        BetterSavesOptions loadedOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);

        string fileText = File.ReadAllText(configurationFilePath);

        Assert.True(File.Exists(configurationFilePath));
        Assert.Equal(createdOptions.BackupIntervalSeconds, loadedOptions.BackupIntervalSeconds);
        Assert.Equal(createdOptions.MaxBackupCount, loadedOptions.MaxBackupCount);
        Assert.Equal(createdOptions.DailyBackupCount, loadedOptions.DailyBackupCount);
        Assert.Contains("\"dailyBackupCount\": 7", fileText, StringComparison.Ordinal);
        Assert.Contains("\"maxBackupCount\": 50", fileText, StringComparison.Ordinal);
        Assert.Contains("\"backupIntervalSeconds\": 60", fileText, StringComparison.Ordinal);
        Assert.Contains("\"deleteBackupsOfDeletedGames\": true", fileText, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileThatNamesOnlySomeSettingsGetsTheDefaultsForTheRest()
    {
        using TestWorkspace workspace = new();
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);
        File.WriteAllText(configurationFilePath, """{ "maxBackupCount": 7 }""");

        BetterSavesOptions loadedOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);

        Assert.Equal(7, loadedOptions.MaxBackupCount);
        Assert.Equal(60, loadedOptions.BackupIntervalSeconds);
        Assert.Equal(7, loadedOptions.DailyBackupCount);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void AFileOfAnEarlierVersionLosesOnlyTheSettingThatIsGone(string wasGameSavedFirst)
    {
        using TestWorkspace workspace = new();
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);
        File.WriteAllText(
            configurationFilePath,
            $$"""{ "backupIntervalSeconds": 90, "maxBackupCount": 33, "saveGameBeforeBackup": {{wasGameSavedFirst}}, "modSettingsRevision": 42, "updateAutomatically": false }""");

        BetterSavesOptions loadedOptions = BetterSavesOptionsStore.LoadOrCreate(configurationFilePath);
        BetterSavesOptionsStore.Save(configurationFilePath, loadedOptions);

        Assert.Equal(90, loadedOptions.BackupIntervalSeconds);
        Assert.Equal(33, loadedOptions.MaxBackupCount);
        Assert.Equal(42, loadedOptions.ModSettingsRevision);
        Assert.False(loadedOptions.UpdateAutomatically);
        Assert.DoesNotContain("saveGameBeforeBackup", File.ReadAllText(configurationFilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void NumbersOutsideTheirRangeAreBroughtBackIntoIt()
    {
        BetterSavesOptions options = new BetterSavesOptions
        {
            BackupIntervalSeconds = 5,
            MaxBackupCount = -5,
            DailyBackupCount = -1,
            ModSettingsRevision = -1,
            GameProcessName = "  "
        }.Normalize();

        Assert.Equal(30, options.BackupIntervalSeconds);
        Assert.Equal(1, options.MaxBackupCount);
        Assert.Equal(0, options.DailyBackupCount);
        Assert.Equal(0, options.ModSettingsRevision);
        Assert.Equal("ProjectZomboid64", options.GameProcessName);
        Assert.Equal(24 * 60 * 60, new BetterSavesOptions { BackupIntervalSeconds = int.MaxValue }.Normalize().BackupIntervalSeconds);
    }

    [Fact]
    public void ABrokenSettingsFileIsReportedAndLeftAsItIs()
    {
        using TestWorkspace workspace = new();
        string configurationFilePath = BetterSavesPaths.GetConfigurationFilePath(workspace.HomePath);
        File.WriteAllText(configurationFilePath, "{ \"backupIntervalSeconds\": ");

        Assert.Throws<InvalidDataException>(() => BetterSavesOptionsStore.LoadOrCreate(configurationFilePath));
        Assert.Equal("{ \"backupIntervalSeconds\": ", File.ReadAllText(configurationFilePath));
    }
}
