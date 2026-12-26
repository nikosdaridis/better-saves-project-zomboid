using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Updating;

namespace BetterSaves.Tests.Updating;

/// <summary>
/// Stands for GitHub, so that no test goes online.
/// </summary>
internal sealed class ReleasesStandIn : HttpMessageHandler
{
    private const int INSTALLER_SIZE = 4_096;

    private readonly ConcurrentQueue<string> _requestedAddresses = [];

    public static Version NewerVersion { get; } = new(ToolVersion.Current.Major + 1, 0, 0);

    public byte[] Installer { get; } = TestWorkspace.RandomBytes(new Random(1), INSTALLER_SIZE);

    public HelperRelease NewerRelease => new(NewerVersion, Convert.ToHexStringLower(SHA256.HashData(Installer)));

    public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

    public bool IsOffline { get; set; }

    public IReadOnlyCollection<string> RequestedAddresses => _requestedAddresses;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _requestedAddresses.Enqueue(request.RequestUri?.AbsoluteUri ?? string.Empty);

        return IsOffline
            ? throw new HttpRequestException("No such host is known.")
            : Task.FromResult(new HttpResponseMessage(StatusCode) { Content = new ByteArrayContent(Installer) });
    }
}

/// <summary>
/// Stands for Windows Installer, so that no test starts a program.
/// </summary>
internal sealed class WindowsInstallerStandIn : IWindowsInstaller
{
    private readonly ConcurrentQueue<byte[]> _installedFiles = [];

    public bool IsCommandLineProgramRunning { get; set; }

    /// <summary>
    /// Null for an installation that works, since that one ends the helper before it could hear of it.
    /// </summary>
    public int? ExitCode { get; set; }

    public Action? OnInstall { get; set; }

    public IReadOnlyCollection<byte[]> InstalledFiles => _installedFiles;

    public async Task<int> InstallAsync(string installerFilePath)
    {
        OnInstall?.Invoke();
        _installedFiles.Enqueue(File.ReadAllBytes(installerFilePath));

        return ExitCode ?? await new TaskCompletionSource<int>().Task;
    }
}
