using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Scripts;
using BetterSaves.Tests.Updating;
using BetterSaves.Updating;
using BetterSaves.Watching;
using Microsoft.Win32.SafeHandles;

namespace BetterSaves.Tests.Watching;

public sealed class WatcherUpdateTests : IDisposable
{
    private const string NO_SUCH_PROCESS_NAME = "better-saves-no-such-game";
    private const string MOD_DIRECTORY_NAME = "WorkshopMod";
    private const string MOD_RELEASE_FILE_PATH = "common/Setup/release.txt";
    private const string RELEASE_REPOSITORY = "someone/some-repository";
    private const string HOT_SAVED_FILE_NAME = "map_t.bin";

    // The watcher goes through the saves in the order of their names, so this one comes after the broken one.
    private const string LAST_SAVE_NAME = "ZLastSave";

    // A time after the year 9999, which Windows stores and .NET refuses to read.
    private const long UNREADABLE_FILE_TIME = 3_000_000_000_000_000_000;

    private static readonly TimeSpan NO_INSTALLATION_OBSERVATION_TIME = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan EXIT_TIMEOUT = TimeSpan.FromSeconds(30);

    // The mod reports every 5 seconds, and the save counts as left once the last report is older than 6.
    // With so rare a heartbeat the game hears of the update only when the watcher tells it at once.
    private static readonly WatcherTimings LEFT_SOON_TIMINGS = WatcherTestTimings.FAST with
    {
        ModReportMaximumAge = TimeSpan.FromSeconds(6),
        HeartbeatInterval = TimeSpan.FromHours(1)
    };

    private static readonly WatcherTimings LATE_BACKUP_TIMINGS = WatcherTestTimings.FAST with { ClosedSaveQuiet = TimeSpan.FromSeconds(2) };

    private readonly ReleasesStandIn _releases = new();
    private readonly WindowsInstallerStandIn _windowsInstaller = new();
    private readonly RecordingLog _updaterLog = new();

    public void Dispose() => _releases.Dispose();

    [Fact]
    public void AnUpdateThatComesInsideASaveGoesInOnceTheSaveIsLeft()
    {
        using TestWorkspace workspace = CreateWorkspace(GameStandIn.GetProcessName());
        using SimulatedGame game = new(workspace, modDirectoryPath: ReleaseMod(workspace));
        using HelperUpdater updater = CreateUpdater(workspace);
        game.Start();
        using RunningWatcher watcher = new(workspace, LEFT_SOON_TIMINGS, updater: updater);

        using (GameStandIn.OpenDatabase(workspace))
        {
            WaitForUpdateState(game, ModProtocol.WAITING_UPDATE_STATE, watcher);
            Thread.Sleep(NO_INSTALLATION_OBSERVATION_TIME);

            Assert.Empty(_windowsInstaller.InstalledFiles);
        }

        game.EnterMainMenu();

        WaitForInstallation(watcher);
        WaitForUpdateState(game, ModProtocol.INSTALLING_UPDATE_STATE, watcher);
        Assert.Equal(_releases.Installer, Assert.Single(_windowsInstaller.InstalledFiles));
    }

    [Fact]
    public void AWatcherThatEndsForItsUpdateDoesNotSayThatItHasStopped()
    {
        using TestWorkspace workspace = CreateWorkspace(NO_SUCH_PROCESS_NAME);
        using HelperUpdater updater = CreateUpdater(workspace);
        PassOnRelease(workspace);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        using (RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, updater: updater))
        {
            WaitForInstallation(watcher);

            // As the new installer does it.
            WatcherCommands.RequestStop(workspace.Paths.CommandDirectoryPath);
            Assert.True(watcher.WaitForExit(EXIT_TIMEOUT), "The watcher did not end after a stop request.");
        }

        Assert.True(ModProtocol.TryParse(File.ReadAllText(channel.AnnouncementFilePath), out Dictionary<string, string> valueMap));
        Assert.Equal(ModProtocol.INSTALLING_UPDATE_STATE, valueMap[ModProtocol.UPDATE_STATE_KEY]);
        Assert.Equal(ModProtocol.FALSE_VALUE, valueMap[ModProtocol.STOPPED_KEY]);
    }

    [Fact]
    public void TheSettingsSayWhetherTheHelperGoesOnline()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = NO_SUCH_PROCESS_NAME, UpdateAutomatically = false });
        workspace.WriteSampleSave();
        using HelperUpdater updater = CreateUpdater(workspace);
        PassOnRelease(workspace);
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, usesSettingsFile: true, updater: updater);
        watcher.WaitForBackups(1);
        Thread.Sleep(NO_INSTALLATION_OBSERVATION_TIME);

        Assert.Empty(_releases.RequestedAddresses);

        SettingsFile.Save(workspace, workspace.Options with { UpdateAutomatically = true });

        WaitForInstallation(watcher);
        Assert.Single(_releases.RequestedAddresses);
    }

    [Fact]
    public void AnUpdateWaitsForAGoBackThatIsUnderWay()
    {
        using TestWorkspace workspace = CreateWorkspace(GameStandIn.GetProcessName());

        // Otherwise the save would count as loaded, and the update would wait for that alone.
        workspace.MarkEverySaveFileWrittenLongAgo();

        using SimulatedGame game = new(workspace);
        using HelperUpdater updater = CreateUpdater(workspace);
        game.EnterMainMenu();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, updater: updater);
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        using (GameStandIn.OpenDatabase(workspace))
        {
            Assert.True(game.Mod.Restore(workspace.Identity.ToString(), backup.FileName).WasAsked);
            Waiting.Until(
                () => channel.TryReadAnnouncedCommand() is { State: ModCommandState.Ready },
                $"The go-back never waited for the save. The watcher's log:{Environment.NewLine}{watcher.Log}");

            PassOnRelease(workspace);
            Waiting.Until(() => updater.State == HelperUpdateState.Waiting, $"The update was never fetched. Its log:{Environment.NewLine}{_updaterLog}");
            Thread.Sleep(NO_INSTALLATION_OBSERVATION_TIME);

            Assert.Empty(_windowsInstaller.InstalledFiles);
        }

        WaitForInstallation(watcher);
        Assert.Equal(ModCommandState.Done, channel.TryReadAnnouncedCommand()?.State);
    }

    [Fact]
    public void AnUpdateWaitsForABackupThatIsStillDue()
    {
        using TestWorkspace workspace = CreateWorkspace(NO_SUCH_PROCESS_NAME);
        using HelperUpdater updater = CreateUpdater(workspace);
        int backupCountAtInstallation = 0;
        _windowsInstaller.OnInstall = () => backupCountAtInstallation = workspace.Repository.ListBackups(workspace.Identity).Count;
        PassOnRelease(workspace);

        using RunningWatcher watcher = new(workspace, LATE_BACKUP_TIMINGS, updater: updater);

        WaitForInstallation(watcher);
        Assert.Equal(1, backupCountAtInstallation);
    }

    [Fact]
    public void ASaveThatCannotBeReadHoldsBackNeitherTheOtherSavesNorTheUpdate()
    {
        using TestWorkspace workspace = CreateWorkspace(NO_SUCH_PROCESS_NAME);
        using HelperUpdater updater = CreateUpdater(workspace);
        SaveIdentity lastIdentity = new(TestWorkspace.GAME_MODE, LAST_SAVE_NAME);
        string lastSaveDirectoryPath = workspace.Paths.GetSaveDirectoryPath(lastIdentity);
        Directory.CreateDirectory(lastSaveDirectoryPath);
        File.WriteAllBytes(Path.Combine(lastSaveDirectoryPath, HOT_SAVED_FILE_NAME), [1, 2, 3]);
        MakeWriteTimeUnreadable(Path.Combine(workspace.SaveDirectoryPath, HOT_SAVED_FILE_NAME));
        PassOnRelease(workspace);

        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, updater: updater);

        WaitForInstallation(watcher);
        Assert.Single(workspace.Repository.ListBackups(lastIdentity));
        Assert.Empty(workspace.Repository.ListBackups(workspace.Identity));
        Assert.Contains($"The backup of {workspace.Identity} failed (attempt 1 in a row).", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUpdateGoesInEvenWhenEveryLookOfTheWatcherFails()
    {
        using TestWorkspace workspace = CreateWorkspace(NO_SUCH_PROCESS_NAME);
        using HelperUpdater updater = CreateUpdater(workspace);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, game: null, CancellationToken.None);
        MakeWriteTimeUnreadable(backup.FilePath);
        PassOnRelease(workspace);

        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, updater: updater);

        WaitForInstallation(watcher);
        Assert.Contains("One pass of the watcher failed.", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelperThatAnUpdateBroughtDeletesWhatTheUpdateLeft()
    {
        using TestWorkspace workspace = CreateWorkspace(NO_SUCH_PROCESS_NAME);
        using HelperUpdater updater = CreateUpdater(workspace);
        string updateDirectoryPath = workspace.Paths.UpdateDirectoryPath;
        UpdateAttempt attempt = new(ToolVersion.Current, Game: null);
        Directory.CreateDirectory(updateDirectoryPath);
        File.WriteAllBytes(Path.Combine(updateDirectoryPath, HelperUpdater.INSTALLER_FILE_NAME), _releases.Installer);
        File.WriteAllBytes(Path.Combine(updateDirectoryPath, HelperUpdater.ATTEMPT_FILE_NAME), JsonSerializer.SerializeToUtf8Bytes(attempt, BetterSavesJsonContext.Default.UpdateAttempt));

        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, updater: updater);

        Waiting.Until(() => !Directory.Exists(updateDirectoryPath), $"The update's files were never deleted. The watcher's log:{Environment.NewLine}{watcher.Log}");
    }

    private static TestWorkspace CreateWorkspace(string gameProcessName)
    {
        TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = gameProcessName });
        workspace.WriteSampleSave();
        return workspace;
    }

    private HelperUpdater CreateUpdater(TestWorkspace workspace) =>
        new(workspace.Paths.UpdateDirectoryPath, WatcherTestTimings.FAST, _releases, _windowsInstaller, _updaterLog);

    private string ReleaseMod(TestWorkspace workspace)
    {
        HelperRelease release = _releases.NewerRelease;
        string modDirectoryPath = Path.Combine(workspace.RootPath, MOD_DIRECTORY_NAME);
        string releaseFilePath = Path.Combine(modDirectoryPath, MOD_RELEASE_FILE_PATH);

        Directory.CreateDirectory(Path.GetDirectoryName(releaseFilePath) ?? modDirectoryPath);
        File.WriteAllText(releaseFilePath, MakeRelease.GetReleaseFileContent(release.Version.ToString(), release.InstallerFingerprint, RELEASE_REPOSITORY));
        return modDirectoryPath;
    }

    /// <summary>
    /// Writes what the mod writes in the main menu.
    /// </summary>
    private void PassOnRelease(TestWorkspace workspace)
    {
        HelperRelease release = _releases.NewerRelease;
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);

        Directory.CreateDirectory(channel.DirectoryPath);
        File.WriteAllText(channel.ReleaseFilePath, ModProtocol.Format(
        [
            new(ModProtocol.PROTOCOL_KEY, ModProtocol.ToText(ModProtocol.PROTOCOL_VERSION)),
            new(ModProtocol.HELPER_VERSION_KEY, release.Version.ToString()),
            new(ModProtocol.HELPER_FINGERPRINT_KEY, release.InstallerFingerprint)
        ]));
    }

    private void WaitForInstallation(RunningWatcher watcher) => Waiting.Until(
        () => _windowsInstaller.InstalledFiles.Count == 1,
        $"The update was never installed. Its log:{Environment.NewLine}{_updaterLog}{Environment.NewLine}The watcher's log:{Environment.NewLine}{watcher.Log}");

    private void WaitForUpdateState(SimulatedGame game, string expectedState, RunningWatcher watcher) => Waiting.Until(
        () => game.Mod.GetHelperUpdateState() == expectedState,
        $"The mod never heard that the update is {expectedState}. The update's log:{Environment.NewLine}{_updaterLog}{Environment.NewLine}The watcher's log:{Environment.NewLine}{watcher.Log}");

    private static void MakeWriteTimeUnreadable(string filePath)
    {
        using SafeFileHandle fileHandle = File.OpenHandle(filePath, FileMode.Open, FileAccess.ReadWrite);

        if (!SetFileTime(fileHandle, creationTime: 0, lastAccessTime: 0, UNREADABLE_FILE_TIME))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileTime(SafeFileHandle fileHandle, nint creationTime, nint lastAccessTime, in long lastWriteTime);
}
