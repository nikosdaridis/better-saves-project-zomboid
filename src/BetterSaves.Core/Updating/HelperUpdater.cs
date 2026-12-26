using System.Security.Cryptography;
using System.Text.Json;
using BetterSaves.Configuration;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;

namespace BetterSaves.Updating;

/// <summary>
/// Nothing else in the helper may go online, because the Workshop page promises it.
/// </summary>
public sealed class HelperUpdater(
    string updateDirectoryPath,
    WatcherTimings timings,
    HttpMessageHandler messageHandler,
    IWindowsInstaller windowsInstaller,
    IBetterSavesLog log) : IDisposable
{
    internal const string RELEASES_ADDRESS = "https://github.com/nikosdaridis/better-saves-project-zomboid/releases/download";
    internal const string INSTALLER_FILE_NAME = "BetterSavesSetup.msi";
    internal const string ATTEMPT_FILE_NAME = "attempt.json";

    private const int MAXIMUM_INSTALLER_BYTES = 64 * 1024 * 1024;
    private const int OTHER_INSTALLATION_RUNS_EXIT_CODE = 1618;

    private readonly string _installerFilePath = Path.Combine(updateDirectoryPath, INSTALLER_FILE_NAME);
    private readonly string _attemptFilePath = Path.Combine(updateDirectoryPath, ATTEMPT_FILE_NAME);
    private readonly CancellationTokenSource _disposalSource = new();
    private UpdateAttempt? _lastAttempt;
    private byte[] _installer = [];
    private Task<HelperUpdateState>? _step;
    private bool _hasLeftovers;

    public HelperUpdateState State { get; private set; }

    public bool IsUnderWay => State is HelperUpdateState.Fetching or HelperUpdateState.Waiting or HelperUpdateState.Installing;

    public bool IsReadyToInstall => State == HelperUpdateState.Waiting && !windowsInstaller.IsCommandLineProgramRunning;

    /// <summary>
    /// A failed installation starts the old helper again, which must not try the same at once.
    /// </summary>
    public void Resume()
    {
        if (TryReadAttempt() is not UpdateAttempt attempt)
        {
            return;
        }

        if (attempt.Version <= ToolVersion.Current)
        {
            log.Info($"Better Saves was updated to {ToolVersion.Text}.");
            _hasLeftovers = true;
            return;
        }

        log.Warning($"Better Saves {attempt.Version} was not installed, so {ToolVersion.Text} goes on.");
        _lastAttempt = attempt;
        State = HelperUpdateState.NotInstalled;
    }

    public void Look(HelperRelease? release, GameProcessInfo? game)
    {
        DeleteLeftovers();

        if (_step is { IsCompleted: true } finishedStep)
        {
            _step = null;
            State = finishedStep.Result;
        }

        if (IsUnderWay || release is null)
        {
            return;
        }

        if (release.Version <= ToolVersion.Current)
        {
            State = HelperUpdateState.None;
        }
        else if (_lastAttempt is null || (game is not null && game != _lastAttempt.Game))
        {
            _lastAttempt = new UpdateAttempt(release.Version, game);
            State = HelperUpdateState.Fetching;
            _step = Task.Run(() => FetchAsync(release));
        }
    }

    public void Install()
    {
        State = HelperUpdateState.Installing;
        _step = Task.Run(InstallAsync);
    }

    /// <summary>
    /// It never waits for Windows Installer, which itself waits for this program to end.
    /// </summary>
    public void Dispose()
    {
        _disposalSource.Cancel();
        _disposalSource.Dispose();
    }

    private async Task<HelperUpdateState> FetchAsync(HelperRelease release)
    {
        string address = $"{RELEASES_ADDRESS}/v{release.Version}/{INSTALLER_FILE_NAME}";

        try
        {
            log.Info($"Better Saves {release.Version} is out and is fetched from {address}.");

            using HttpClient client = new(messageHandler, disposeHandler: false) { Timeout = timings.InstallerFetchTimeout, MaxResponseContentBufferSize = MAXIMUM_INSTALLER_BYTES };
            byte[] installer = await client.GetByteArrayAsync(address, _disposalSource.Token);

            if (!Convert.ToHexString(SHA256.HashData(installer)).Equals(release.InstallerFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                log.Warning($"The file at {address} is not the one that the mod names, so it was thrown away.");
                return HelperUpdateState.WrongFile;
            }

            log.Info($"Better Saves {release.Version} is here. It goes in once no save is loaded.");
            _installer = installer;
            return HelperUpdateState.Waiting;
        }
        catch (Exception exception) when (!_disposalSource.IsCancellationRequested)
        {
            log.Warning($"Better Saves {release.Version} could not be fetched: {exception.Message}");
            return HelperUpdateState.Unreachable;
        }
    }

    private async Task<HelperUpdateState> InstallAsync()
    {
        try
        {
            Directory.CreateDirectory(updateDirectoryPath);
            await File.WriteAllBytesAsync(_installerFilePath, _installer);
            await File.WriteAllBytesAsync(_attemptFilePath, JsonSerializer.SerializeToUtf8Bytes(_lastAttempt, BetterSavesJsonContext.Default.UpdateAttempt));

            log.Info("The update is being installed.");
            int exitCode = await windowsInstaller.InstallAsync(_installerFilePath);

            if (exitCode == OTHER_INSTALLATION_RUNS_EXIT_CODE)
            {
                log.Info("Windows is busy with another installation, so this one is tried again in a moment.");
                await Task.Delay(timings.OtherInstallationPause, _disposalSource.Token);
                return HelperUpdateState.Waiting;
            }

            // An installation that works ends this program first, so only a failed one gets here.
            log.Warning($"The update was not installed. Windows Installer ended with code {exitCode}.");
        }
        catch (Exception exception) when (!_disposalSource.IsCancellationRequested)
        {
            log.Warning($"The update was not installed: {exception.Message}");
        }

        _installer = [];
        return HelperUpdateState.NotInstalled;
    }

    private UpdateAttempt? TryReadAttempt()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(_attemptFilePath), BetterSavesJsonContext.Default.UpdateAttempt);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void DeleteLeftovers()
    {
        if (!_hasLeftovers)
        {
            return;
        }

        try
        {
            Directory.Delete(updateDirectoryPath, recursive: true);
            _hasLeftovers = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Windows Installer still has the installer open, so the next look tries again.
        }
    }
}

internal sealed record UpdateAttempt(Version Version, GameProcessInfo? Game);
