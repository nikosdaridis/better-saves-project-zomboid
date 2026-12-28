using System.Text;
using System.Text.RegularExpressions;
using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Scripts;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModReleaseTests : IDisposable
{
    private const string LUA_DIRECTORY_NAME = "Lua";
    private const string MOD_DIRECTORY_NAME = "WorkshopMod";
    private const string RELEASE_FILE_PATH = "common/Setup/release.txt";
    private const string CHANGE_LOG_FILE_PATH = "common/ChangeLog.txt";
    private const string SHIPPED_MOD_FILES_DIRECTORY_NAME = "ModFiles";
    private const string MOD_INFO_FILE_NAME = "mod.info";
    private const string MOD_VERSION_KEY = "modversion";
    private const string VERSIONED_MOD_DIRECTORY_NAME = "42";
    private const string CLIENT_SCRIPT_FILE_NAME = "BetterSavesClient.lua";

    // As the mod Mod Update and Alert System reads a change log, with the newest entry at its end.
    private static readonly Regex CHANGE_LOG_ENTRY_PATTERN = new(@"\[ (?<title>[^\]]+) \](?<text>.*?)\[ ------ \]", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex REQUIRED_HELPER_VERSION_PATTERN = new("^local REQUIRED_WATCHER_VERSION = \"([^\"]+)\"", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private const string FINGERPRINT = "3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4";
    private const string RELEASE_REPOSITORY = "someone/some-repository";
    private const string RUNNING_HELPER_VERSION = "1.4.0";
    private const string NEWER_HELPER_VERSION = "1.5.0";
    private const string EVEN_NEWER_HELPER_VERSION = "1.6.0";
    private const string TOO_OLD_HELPER_VERSION = "0.0.9";
    private const string PROTECTED_HEALTH = "protected";
    private const string MISSING_HEALTH = "missing";
    private const string STOPPED_HEALTH = "stopped";
    private const string OUTDATED_HEALTH = "outdated";
    private const long START_UNIX_MILLISECONDS = 1_800_000_000_000;

    // Each is a little longer than the wait it has to outlast in the mod script.
    private const int POLL_STEP_MILLISECONDS = 600;
    private const int HEARTBEAT_LIFETIME_MILLISECONDS = 91_000;

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly string _modDirectoryPath;
    private ModScriptHost _mod;
    private long _nowUnixMilliseconds = START_UNIX_MILLISECONDS;

    public ModReleaseTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath);
        _modDirectoryPath = Path.Combine(_workspace.RootPath, MOD_DIRECTORY_NAME);
        _mod = LoadScripts();
    }

    private static string ShippedModDirectoryPath => Path.Combine(AppContext.BaseDirectory, SHIPPED_MOD_FILES_DIRECTORY_NAME);

    public void Dispose()
    {
        try
        {
            Assert.Empty(_mod.ReportedProblems);
        }
        finally
        {
            _workspace.Dispose();
        }
    }

    [Theory]
    [InlineData("1.4.0", "1.4.1")]
    [InlineData("1.4.0", "1.5.0")]
    [InlineData("1.9.0", "1.10.0")]
    [InlineData("1.4.0", "2.0.0")]
    public void AReleaseWithANewerHelperThanTheOneThatRunsSaysWhichVersionIsReady(string runningVersion, string releasedVersion)
    {
        WriteReleaseFile(ReleaseFileOf(releasedVersion));
        AnnounceHelper(runningVersion);

        ShowMainMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Equal(releasedVersion, _mod.GetReadyHelperVersion());
    }

    [Theory]
    [InlineData("1.4.0", "1.4.0")]
    [InlineData("1.4.1", "1.4.0")]
    [InlineData("1.10.0", "1.9.0")]
    [InlineData("2.0.0", "1.9.9")]
    public void AReleaseWithTheHelperThatRunsOrAnOlderOneOffersNothing(string runningVersion, string releasedVersion)
    {
        WriteReleaseFile(ReleaseFileOf(releasedVersion));
        AnnounceHelper(runningVersion);

        ShowMainMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Fact]
    public void TheReleaseFileIsReadOnceForEveryTimeTheGameLoadsItsScripts()
    {
        WriteReleaseFile(ReleaseFileOf(NEWER_HELPER_VERSION));
        AnnounceHelper(RUNNING_HELPER_VERSION);
        ShowMainMenu();

        WriteReleaseFile(ReleaseFileOf(EVEN_NEWER_HELPER_VERSION));
        AdvanceAndTickInMenu();
        AdvanceAndTickInMenu();

        Assert.Equal(NEWER_HELPER_VERSION, _mod.GetReadyHelperVersion());

        _mod = LoadScripts();
        ShowMainMenu();

        Assert.Equal(EVEN_NEWER_HELPER_VERSION, _mod.GetReadyHelperVersion());
    }

    [Fact]
    public void TheFileOfTheRepositoryOffersNothingBecauseNoReleaseMadeIt()
    {
        CopyShippedFile(RELEASE_FILE_PATH);
        AnnounceHelper(ToolVersion.Text);

        ShowMainMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Theory]
    [InlineData("helperVersion=1.5\nhelperSha256={0}\n")]
    [InlineData("helperVersion=latest\nhelperSha256={0}\n")]
    [InlineData("helperVersion=1.5.0\nhelperSha256=abc123\n")]
    [InlineData("helperVersion=1.5.0\nhelperSha256={0}00\n")]
    [InlineData("helperVersion=1.5.0\nhelperSha256=zz6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4\n")]
    [InlineData("helperSha256={0}\n")]
    [InlineData("")]
    [InlineData("helperVersion=1.5.0\nhelperSha256=\nrepository=\n")]
    [InlineData("helperVersion=1.5.0\nhelperSha256={0}\n")]
    [InlineData("helperVersion=1.5.0\nhelperSha256={0}\nrepository=\n")]
    [InlineData("helperVersion=1.5.0\nhelperSha256={0}\nrepository=not a repository\n")]
    public void AFileThatDoesNotNameAVersionAFingerprintAndARepositoryOffersNothing(string releaseFileFormat)
    {
        WriteReleaseFile(releaseFileFormat.Replace("{0}", FINGERPRINT, StringComparison.Ordinal));
        AnnounceHelper(RUNNING_HELPER_VERSION);

        ShowMainMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Fact]
    public void AGameThatCannotReadTheFilesOfAModOffersNothing()
    {
        WriteReleaseFile(ReleaseFileOf(NEWER_HELPER_VERSION));
        AnnounceHelper(RUNNING_HELPER_VERSION);
        _mod.Evaluate("getModFileReader = nil");

        ShowMainMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Fact]
    public void AGameThatDoesNotKnowTheModsFolderOffersNothing()
    {
        WriteReleaseFile(ReleaseFileOf(NEWER_HELPER_VERSION));
        AnnounceHelper(RUNNING_HELPER_VERSION);
        _mod.ModDirectoryPath = null;

        ShowMainMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Fact]
    public void WithoutAHelperThereIsNoneToBringUpToDate()
    {
        WriteReleaseFile(ReleaseFileOf(NEWER_HELPER_VERSION));

        ShowMainMenu();

        Assert.Equal(MISSING_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Fact]
    public void AHelperThatHasStoppedIsOfferedNoNewerOneUntilItRunsAgain()
    {
        WriteReleaseFile(ReleaseFileOf(NEWER_HELPER_VERSION));
        AnnounceHelper(RUNNING_HELPER_VERSION);
        ShowMainMenu();

        // Step by step, since a jump of the clock looks like a computer that slept.
        for (int silentMilliseconds = 0; silentMilliseconds < HEARTBEAT_LIFETIME_MILLISECONDS; silentMilliseconds += POLL_STEP_MILLISECONDS)
        {
            AdvanceAndTickInMenu();
        }

        Assert.Equal(STOPPED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());

        AnnounceHelper(RUNNING_HELPER_VERSION);
        AdvanceAndTickInMenu();

        Assert.Equal(PROTECTED_HEALTH, _mod.GetHealth());
        Assert.Equal(NEWER_HELPER_VERSION, _mod.GetReadyHelperVersion());
    }

    [Fact]
    public void AHelperThatIsTooOldForTheModIsOutdatedAndNotAnUpdateThatIsReady()
    {
        WriteReleaseFile(ReleaseFileOf(NEWER_HELPER_VERSION));
        AnnounceHelper(TOO_OLD_HELPER_VERSION);

        ShowMainMenu();

        Assert.Equal(OUTDATED_HEALTH, _mod.GetHealth());
        Assert.Null(_mod.GetReadyHelperVersion());
    }

    [Fact]
    public void TheFileInTheRepositoryNamesThisVersionAndNoRelease()
    {
        Dictionary<string, string> valueMap = ReadPairs(Path.Combine(ShippedModDirectoryPath, RELEASE_FILE_PATH));

        Assert.Equal(ToolVersion.Text, valueMap[MakeRelease.HELPER_VERSION_KEY]);
        Assert.Equal(string.Empty, valueMap[MakeRelease.HELPER_FINGERPRINT_KEY]);
        Assert.Equal(string.Empty, valueMap[MakeRelease.REPOSITORY_KEY]);
    }

    [Fact]
    public void TheModAndItsScriptCarryOneVersionThatIsNeverOlderThanThePrograms()
    {
        string modVersion = ReadPairs(Path.Combine(AppContext.BaseDirectory, MOD_INFO_FILE_NAME))[MOD_VERSION_KEY];
        string clientScript = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, CLIENT_SCRIPT_FILE_NAME));

        Assert.Contains($"local MOD_VERSION = \"{modVersion}\"", clientScript, StringComparison.Ordinal);
        Assert.True(Version.Parse(modVersion) >= ToolVersion.Current, $"The mod is at {modVersion} and the programs are at {ToolVersion.Text}.");
    }

    [Theory]
    [InlineData("poster")]
    [InlineData("icon")]
    public void ThePictureThatTheGameShowsWithTheModIsThere(string key)
    {
        string pictureFileName = ReadPairs(Path.Combine(AppContext.BaseDirectory, MOD_INFO_FILE_NAME))[key];

        Assert.True(File.Exists(Path.Combine(ShippedModDirectoryPath, VERSIONED_MOD_DIRECTORY_NAME, pictureFileName)), $"The {key} {pictureFileName} is missing.");
    }

    [Fact]
    public void TheNewestEntryOfTheChangeLogIsAboutThisVersionOfTheMod()
    {
        string modVersion = ReadPairs(Path.Combine(AppContext.BaseDirectory, MOD_INFO_FILE_NAME))[MOD_VERSION_KEY];
        MatchCollection entries = CHANGE_LOG_ENTRY_PATTERN.Matches(File.ReadAllText(Path.Combine(ShippedModDirectoryPath, CHANGE_LOG_FILE_PATH)));

        Assert.NotEmpty(entries);
        Assert.Equal(modVersion, entries[^1].Groups["title"].Value);
        Assert.All(entries, static entry => Assert.False(string.IsNullOrWhiteSpace(entry.Groups["text"].Value)));
    }

    [Fact]
    public void TheModNeedsNoNewerHelperThanTheOneItsReleaseBrings()
    {
        string clientScript = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, CLIENT_SCRIPT_FILE_NAME));
        Match requiredVersion = REQUIRED_HELPER_VERSION_PATTERN.Match(clientScript);

        Assert.True(requiredVersion.Success, "The mod's script does not say which helper it needs.");
        Assert.True(Version.Parse(requiredVersion.Groups[1].Value) <= ToolVersion.Current);
    }

    private ModScriptHost LoadScripts() =>
        new(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _nowUnixMilliseconds) { ModDirectoryPath = _modDirectoryPath };

    private void ShowMainMenu()
    {
        _mod.EnterMainMenu();
        _mod.FrontEndTick();
    }

    private void AdvanceAndTickInMenu(int milliseconds = POLL_STEP_MILLISECONDS)
    {
        _nowUnixMilliseconds += milliseconds;
        _mod.FrontEndTick();
    }

    private void AnnounceHelper(string helperVersion)
    {
        bool wasWritten = _channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = helperVersion,
            HeartbeatUnixMilliseconds = _nowUnixMilliseconds,
            Settings = new BetterSavesOptions()
        });

        Assert.True(wasWritten);
    }

    private static string ReleaseFileOf(string helperVersion) => MakeRelease.GetReleaseFileContent(helperVersion, FINGERPRINT, RELEASE_REPOSITORY);

    private void WriteReleaseFile(string content)
    {
        string releaseFilePath = Path.Combine(_modDirectoryPath, RELEASE_FILE_PATH);

        Directory.CreateDirectory(Path.GetDirectoryName(releaseFilePath) ?? _modDirectoryPath);
        File.WriteAllText(releaseFilePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void CopyShippedFile(string relativePath)
    {
        string targetFilePath = Path.Combine(_modDirectoryPath, relativePath);

        Directory.CreateDirectory(Path.GetDirectoryName(targetFilePath) ?? _modDirectoryPath);
        File.Copy(Path.Combine(ShippedModDirectoryPath, relativePath), targetFilePath);
    }

    private static Dictionary<string, string> ReadPairs(string filePath)
    {
        Dictionary<string, string> valueMap = [];

        foreach (string line in File.ReadLines(filePath))
        {
            int separatorIndex = line.IndexOf('=');

            if (separatorIndex > 0)
            {
                valueMap[line[..separatorIndex]] = line[(separatorIndex + 1)..];
            }
        }

        return valueMap;
    }
}
