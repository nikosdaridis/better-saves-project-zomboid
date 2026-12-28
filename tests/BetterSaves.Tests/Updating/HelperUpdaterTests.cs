using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Scripts;
using BetterSaves.Tests.Installation;
using BetterSaves.Tests.Watching;
using BetterSaves.Updating;

namespace BetterSaves.Tests.Updating;

public sealed class HelperUpdaterTests : IDisposable
{
    private const string OTHER_FINGERPRINT = "3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4";
    private const string WINDOW_SCRIPT_FILE_NAME = "BetterSavesWindow.lua";
    private const string PROGRAM_FILE_EXTENSION = ".exe";
    private const string DIRECTORY_ELEMENT = "Directory";
    private const string NAME_ATTRIBUTE = "Name";

    // What Windows Installer answers while it is busy with something else, and after a failure.
    private const int OTHER_INSTALLATION_RUNS_EXIT_CODE = 1618;
    private const int FAILED_EXIT_CODE = 1603;

    private static readonly Regex PROJECT_ADDRESS_PATTERN = new("^local PROJECT_ADDRESS = \"([^\"]+)\"", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Version OLDER_VERSION = new(0, 0, 9);
    private static readonly WatcherTimings TIMINGS = new() { OtherInstallationPause = TimeSpan.FromMilliseconds(50) };
    private static readonly GameProcessInfo GAME = new(1_000, new DateTimeOffset(2027, 1, 9, 16, 0, 0, TimeSpan.Zero));
    private static readonly GameProcessInfo NEXT_GAME = GAME with { StartedUtc = GAME.StartedUtc.AddHours(2) };

    private readonly TestWorkspace _workspace = new();
    private readonly ReleasesStandIn _releases = new();
    private readonly WindowsInstallerStandIn _windowsInstaller = new();
    private readonly RecordingLog _log = new();
    private readonly HelperUpdater _updater;

    public HelperUpdaterTests() => _updater = CreateUpdater();

    private string UpdateDirectoryPath => _workspace.Paths.UpdateDirectoryPath;

    public void Dispose()
    {
        _updater.Dispose();
        _releases.Dispose();
        _workspace.Dispose();
    }

    [Fact]
    public void ANewerHelperIsFetchedCheckedAndHandedToWindowsInstaller()
    {
        Look(_releases.NewerRelease, GAME);

        Assert.Equal(HelperUpdateState.Fetching, _updater.State);

        LookUntil(HelperUpdateState.Waiting, GAME);

        Assert.Equal([$"{HelperUpdater.RELEASES_ADDRESS}/v{ReleasesStandIn.NewerVersion}/{HelperUpdater.INSTALLER_FILE_NAME}"], _releases.RequestedAddresses);
        Assert.True(_updater.IsReadyToInstall);
        Assert.False(Directory.Exists(UpdateDirectoryPath));

        InstallAndWait(expectedCount: 1);

        Assert.Equal(HelperUpdateState.Installing, _updater.State);
        Assert.Equal(_releases.Installer, Assert.Single(_windowsInstaller.InstalledFiles));
    }

    [Fact]
    public void TheSameAndAnOlderHelperAreNeverFetched()
    {
        Version[] releasedVersions = [ToolVersion.Current, OLDER_VERSION];

        foreach (Version releasedVersion in releasedVersions)
        {
            Look(_releases.NewerRelease with { Version = releasedVersion }, GAME);

            Assert.Equal(HelperUpdateState.None, _updater.State);
        }

        Assert.Empty(_releases.RequestedAddresses);
    }

    [Fact]
    public void AFileWithAnotherFingerprintNeverReachesTheDisk()
    {
        LookUntil(HelperUpdateState.WrongFile, GAME, _releases.NewerRelease with { InstallerFingerprint = OTHER_FINGERPRINT });

        Assert.False(_updater.IsReadyToInstall);
        Assert.False(Directory.Exists(UpdateDirectoryPath));
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.NotFound)]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    public void WhenGitHubDoesNotAnswerTheNextStartOfTheGameTriesAgain(bool isOffline, HttpStatusCode statusCode)
    {
        _releases.IsOffline = isOffline;
        _releases.StatusCode = statusCode;

        LookUntil(HelperUpdateState.Unreachable, GAME);
        Look(_releases.NewerRelease, GAME);
        Look(_releases.NewerRelease, game: null);

        // The mod may be writing its file at this very moment.
        Look(release: null, NEXT_GAME);

        Assert.Equal(HelperUpdateState.Unreachable, _updater.State);
        Assert.Single(_releases.RequestedAddresses);

        _releases.IsOffline = false;
        _releases.StatusCode = HttpStatusCode.OK;

        LookUntil(HelperUpdateState.Waiting, NEXT_GAME);
    }

    [Fact]
    public void WhileWindowsInstallsSomethingElseTheUpdateWaits()
    {
        _windowsInstaller.ExitCode = OTHER_INSTALLATION_RUNS_EXIT_CODE;
        LookUntil(HelperUpdateState.Waiting, GAME);
        InstallAndWait(expectedCount: 1);

        LookUntil(HelperUpdateState.Waiting, GAME);
        InstallAndWait(expectedCount: 2);

        Assert.All(_windowsInstaller.InstalledFiles, installedFile => Assert.Equal(_releases.Installer, installedFile));
        Assert.Single(_releases.RequestedAddresses);
    }

    [Fact]
    public void AnInstallationThatFailedIsTriedAgainAtTheNextStartOfTheGame()
    {
        _windowsInstaller.ExitCode = FAILED_EXIT_CODE;
        LookUntil(HelperUpdateState.Waiting, GAME);
        InstallAndWait(expectedCount: 1);

        LookUntil(HelperUpdateState.NotInstalled, GAME);
        Look(_releases.NewerRelease, GAME);

        Assert.Equal(HelperUpdateState.NotInstalled, _updater.State);
        Assert.Single(_releases.RequestedAddresses);

        LookUntil(HelperUpdateState.Waiting, NEXT_GAME);
    }

    [Fact]
    public void TheOldHelperThatComesBackAfterAFailureDoesNotTryTheSameAgainAtOnce()
    {
        LookUntil(HelperUpdateState.Waiting, GAME);
        InstallAndWait(expectedCount: 1);

        using HelperUpdater updaterAfterwards = CreateUpdater();
        updaterAfterwards.Resume();
        updaterAfterwards.Look(_releases.NewerRelease, GAME, isWanted: true);

        Assert.Equal(HelperUpdateState.NotInstalled, updaterAfterwards.State);

        updaterAfterwards.Look(_releases.NewerRelease, NEXT_GAME, isWanted: true);

        Assert.Equal(HelperUpdateState.Fetching, updaterAfterwards.State);
    }

    [Fact]
    public void TheNewHelperDeletesWhatTheUpdateLeftOnceWindowsInstallerLetsGoOfIt()
    {
        WriteAttempt(JsonSerializer.SerializeToUtf8Bytes(new UpdateAttempt(ToolVersion.Current, GAME), BetterSavesJsonContext.Default.UpdateAttempt));

        using (FileStream installer = new(Path.Combine(UpdateDirectoryPath, HelperUpdater.INSTALLER_FILE_NAME), FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            _updater.Resume();
            Look(release: null, GAME);

            Assert.True(File.Exists(installer.Name));
        }

        Look(release: null, GAME);

        Assert.False(Directory.Exists(UpdateDirectoryPath));
        Assert.Equal(HelperUpdateState.None, _updater.State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"version\": \"soon\" }")]
    [InlineData("null")]
    public void ABrokenNoteAboutTheLastAttemptIsLikeNone(string attemptText)
    {
        WriteAttempt(Encoding.UTF8.GetBytes(attemptText));

        _updater.Resume();

        Assert.Equal(HelperUpdateState.None, _updater.State);

        LookUntil(HelperUpdateState.Waiting, GAME);
    }

    [Fact]
    public void WithUpdatesSwitchedOffTheHelperNeverGoesOnline()
    {
        LookWithUpdatesSwitchedOff();
        LookWithUpdatesSwitchedOff();

        Assert.Equal(HelperUpdateState.None, _updater.State);
        Assert.Empty(_releases.RequestedAddresses);
    }

    [Fact]
    public void SwitchingUpdatesOffCallsOffAFetchThatIsUnderWay()
    {
        _releases.IsSilent = true;
        Look(_releases.NewerRelease, GAME);
        Waiting.Until(() => _releases.RequestedAddresses.Count == 1, $"The fetch never began. The log:{Environment.NewLine}{_log}");

        LookWithUpdatesSwitchedOff();

        Assert.Equal(HelperUpdateState.None, _updater.State);
        Waiting.Until(() => _releases.CalledOffCount == 1, "The fetch went on after updates were switched off.");
    }

    [Fact]
    public void SwitchingUpdatesOffDropsWhatWasFetchedAndSwitchingThemOnFetchesItAtOnce()
    {
        LookUntil(HelperUpdateState.Waiting, GAME);

        LookWithUpdatesSwitchedOff();

        Assert.Equal(HelperUpdateState.None, _updater.State);
        Assert.False(_updater.IsReadyToInstall);

        LookUntil(HelperUpdateState.Waiting, GAME);

        Assert.Equal(2, _releases.RequestedAddresses.Count);
    }

    [Fact]
    public void SwitchingUpdatesOffForgetsAnUpdateThatFailed()
    {
        _releases.IsOffline = true;
        LookUntil(HelperUpdateState.Unreachable, GAME);

        LookWithUpdatesSwitchedOff();

        Assert.Equal(HelperUpdateState.None, _updater.State);
    }

    [Fact]
    public void SwitchingUpdatesOffLeavesAnInstallationThatRunsAlone()
    {
        LookUntil(HelperUpdateState.Waiting, GAME);
        InstallAndWait(expectedCount: 1);

        LookWithUpdatesSwitchedOff();

        Assert.Equal(HelperUpdateState.Installing, _updater.State);
    }

    [Fact]
    public void AnUpdateThatWaitsForAnotherInstallationIsDroppedOnceUpdatesAreSwitchedOff()
    {
        _windowsInstaller.ExitCode = OTHER_INSTALLATION_RUNS_EXIT_CODE;
        LookUntil(HelperUpdateState.Waiting, GAME);
        InstallAndWait(expectedCount: 1);

        Waiting.Until(
            () =>
            {
                LookWithUpdatesSwitchedOff();
                return _updater.State == HelperUpdateState.None;
            },
            $"The update still waits. The log:{Environment.NewLine}{_log}");

        Assert.False(_updater.IsReadyToInstall);
    }

    [Fact]
    public void WhileTheRescueToolRunsNothingIsInstalled()
    {
        _windowsInstaller.IsCommandLineProgramRunning = true;
        LookUntil(HelperUpdateState.Waiting, GAME);

        Assert.False(_updater.IsReadyToInstall);

        _windowsInstaller.IsCommandLineProgramRunning = false;

        Assert.True(_updater.IsReadyToInstall);
    }

    [Fact]
    public void TheAddressLeadsToWhatAReleaseOfThisProjectHolds()
    {
        string windowScript = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, WINDOW_SCRIPT_FILE_NAME));
        Match projectAddress = PROJECT_ADDRESS_PATTERN.Match(windowScript);

        Assert.True(projectAddress.Success, "The mod's window does not say where the project lives.");
        Assert.Equal(HelperUpdater.RELEASES_ADDRESS, $"https://{projectAddress.Groups[1].Value}/releases/download");
        Assert.Equal(MakeRelease.INSTALLER_FILE_NAME, HelperUpdater.INSTALLER_FILE_NAME);
    }

    [Fact]
    public void OnlyTheCopyThatTheInstallerPutInPlaceIsReplacedByAnUpdate()
    {
        IEnumerable<string> directoryNames = InstallerSources.LoadPackage()
            .Descendants(InstallerSources.WIX_NAMESPACE + DIRECTORY_ELEMENT)
            .Select(static (XElement directory) => InstallerSources.ReadAttribute(directory, NAME_ATTRIBUTE));
        string installDirectoryPath = Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), .. directoryNames]);

        Assert.True(WindowsInstaller.IsInstalled(installDirectoryPath));
        Assert.True(WindowsInstaller.IsInstalled(installDirectoryPath.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.False(WindowsInstaller.IsInstalled(AppContext.BaseDirectory));
        Assert.Equal(WindowsInstaller.COMMAND_LINE_PROCESS_NAME + PROGRAM_FILE_EXTENSION, InstallerSources.CommandLineFileName);
    }

    private HelperUpdater CreateUpdater() => new(UpdateDirectoryPath, TIMINGS, _releases, _windowsInstaller, _log);

    private void Look(HelperRelease? release, GameProcessInfo? game) => _updater.Look(release, game, isWanted: true);

    private void LookWithUpdatesSwitchedOff() => _updater.Look(_releases.NewerRelease, GAME, isWanted: false);

    private void LookUntil(HelperUpdateState expectedState, GameProcessInfo game, HelperRelease? release = null) => Waiting.Until(
        () =>
        {
            Look(release ?? _releases.NewerRelease, game);
            return _updater.State == expectedState;
        },
        $"The update never got to {expectedState}. Its log:{Environment.NewLine}{_log}");

    private void InstallAndWait(int expectedCount)
    {
        _updater.Install();
        Waiting.Until(() => _windowsInstaller.InstalledFiles.Count == expectedCount, $"Windows Installer was not started {expectedCount} time(s). The log:{Environment.NewLine}{_log}");
    }

    private void WriteAttempt(byte[] attempt)
    {
        Directory.CreateDirectory(UpdateDirectoryPath);
        File.WriteAllBytes(Path.Combine(UpdateDirectoryPath, HelperUpdater.ATTEMPT_FILE_NAME), attempt);
    }
}
