using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Scripts;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModUpdateTests : IDisposable
{
    private const string LUA_DIRECTORY_NAME = "Lua";
    private const string MOD_DIRECTORY_NAME = "WorkshopMod";
    private const string RELEASE_FILE_PATH = "common/Setup/release.txt";
    private const string FINGERPRINT = "3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4";
    private const string RELEASE_REPOSITORY = "someone/some-repository";
    private const string RELEASED_VERSION = "1.5.0";
    private const long START_UNIX_MILLISECONDS = 1_800_000_000_000;

    // A little longer than the mod script waits between two looks at the helper's file.
    private const int POLL_STEP_MILLISECONDS = 600;

    private readonly TestWorkspace _workspace = new();
    private readonly ModChannel _channel;
    private readonly string _modDirectoryPath;
    private long _nowUnixMilliseconds = START_UNIX_MILLISECONDS;

    public ModUpdateTests()
    {
        _channel = new ModChannel(_workspace.Paths.ModChannelDirectoryPath, _workspace.Paths.ModStorageChannelDirectoryPath);
        _modDirectoryPath = Path.Combine(_workspace.RootPath, MOD_DIRECTORY_NAME);
    }

    public void Dispose() => _workspace.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InTheMainMenuTheModAlreadyTellsTheHelperWhichVersionItWasReleasedWith(bool hasModStorage)
    {
        WriteReleaseFile(MakeRelease.GetReleaseFileContent(RELEASED_VERSION, FINGERPRINT, RELEASE_REPOSITORY));
        ModScriptHost mod = LoadScripts(hasModStorage);

        mod.EnterMainMenu();
        mod.FrontEndTick();

        Assert.Equal(new HelperRelease(Version.Parse(RELEASED_VERSION), FINGERPRINT), _channel.TryReadHelperRelease());
        Assert.Empty(mod.ReportedProblems);
    }

    [Fact]
    public void TheModTellsItOnceForEveryTimeTheGameLoadsItsScripts()
    {
        WriteReleaseFile(MakeRelease.GetReleaseFileContent(RELEASED_VERSION, FINGERPRINT, RELEASE_REPOSITORY));
        ModScriptHost mod = LoadScripts();
        mod.EnterMainMenu();
        mod.FrontEndTick();
        File.Delete(_channel.ReleaseFilePath);

        AdvanceAndTickInMenu(mod);

        Assert.False(File.Exists(_channel.ReleaseFilePath));

        ModScriptHost modAfterwards = LoadScripts();
        modAfterwards.StartGame();
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        modAfterwards.Tick();

        Assert.True(File.Exists(_channel.ReleaseFilePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("helperVersion=1.5.0\nhelperSha256=\nrepository=\n")]
    [InlineData("helperVersion=latest\nhelperSha256=3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4\nrepository=someone/some-repository\n")]
    public void AModThatNoReleaseMadeTellsTheHelperNothing(string releaseFileContent)
    {
        WriteReleaseFile(releaseFileContent);
        ModScriptHost mod = LoadScripts();

        mod.EnterMainMenu();
        mod.FrontEndTick();

        Assert.False(File.Exists(_channel.ReleaseFilePath));
        Assert.Empty(mod.ReportedProblems);
    }

    [Fact]
    public void TheModKeepsUpWithWhatTheHelperSaysAboutItsUpdate()
    {
        ModScriptHost mod = LoadScripts();
        mod.EnterMainMenu();
        mod.FrontEndTick();

        Assert.Equal(string.Empty, mod.GetHelperUpdateState());

        Announce(HelperUpdateState.Fetching);
        AdvanceAndTickInMenu(mod);

        Assert.Equal(ModProtocol.FETCHING_UPDATE_STATE, mod.GetHelperUpdateState());

        Announce(HelperUpdateState.None);
        AdvanceAndTickInMenu(mod);

        Assert.Equal(string.Empty, mod.GetHelperUpdateState());
    }

    private ModScriptHost LoadScripts(bool hasModStorage = false) =>
        new(Path.Combine(_workspace.Paths.ZomboidUserPath, LUA_DIRECTORY_NAME), () => _nowUnixMilliseconds, hasModStorage: hasModStorage) { ModDirectoryPath = _modDirectoryPath };

    private void AdvanceAndTickInMenu(ModScriptHost mod)
    {
        _nowUnixMilliseconds += POLL_STEP_MILLISECONDS;
        mod.FrontEndTick();
    }

    private void Announce(HelperUpdateState updateState)
    {
        bool wasWritten = _channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            HeartbeatUnixMilliseconds = _nowUnixMilliseconds,
            Settings = new BetterSavesOptions(),
            UpdateState = updateState
        });

        Assert.True(wasWritten);
    }

    private void WriteReleaseFile(string content)
    {
        string releaseFilePath = Path.Combine(_modDirectoryPath, RELEASE_FILE_PATH);

        Directory.CreateDirectory(Path.GetDirectoryName(releaseFilePath) ?? _modDirectoryPath);
        File.WriteAllText(releaseFilePath, content);
    }
}
