using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using BetterSaves.Scripts;

namespace BetterSaves.Tests.Installation;

public sealed class MakeReleaseTests : IDisposable
{
    private const string REPOSITORY_DIRECTORY_NAME = "repository";
    private const string RELEASE_REPOSITORY = "someone/some-repository";
    private const int INSTALLER_SIZE = 4_096;

    private readonly byte[] _lastInstaller = TestWorkspace.RandomBytes(new Random(1), INSTALLER_SIZE);
    private readonly TestWorkspace _workspace = new();
    private readonly string _rootDirectoryPath;
    private readonly string _outputDirectoryPath;

    public MakeReleaseTests()
    {
        _rootDirectoryPath = Path.Combine(_workspace.RootPath, REPOSITORY_DIRECTORY_NAME);
        _outputDirectoryPath = Path.Combine(_rootDirectoryPath, MakeRelease.OUTPUT_PATH);
    }

    private string WorkshopArchiveFilePath => Path.Combine(_outputDirectoryPath, MakeRelease.WORKSHOP_ARCHIVE_FILE_NAME);

    public void Dispose() => _workspace.Dispose();

    [Theory]
    [InlineData("0.9.1", "0.9.2")]
    [InlineData("0.9.9", "0.10.0")]
    public void AReleaseOfTheModAloneKeepsTheLastHelper(string helperVersion, string modVersion)
    {
        using ReleasesStandIn releases = new(helperVersion, _lastInstaller);
        WriteRepository(helperVersion, modVersion, modVersion);

        MakeRelease.Make(_rootDirectoryPath, new GitHubRelease(RELEASE_REPOSITORY, $"v{modVersion}"), releases);

        Assert.Equal(_lastInstaller, File.ReadAllBytes(Path.Combine(_outputDirectoryPath, MakeRelease.INSTALLER_FILE_NAME)));

        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(_lastInstaller));
        using ZipArchive archive = ZipFile.OpenRead(WorkshopArchiveFilePath);

        Assert.Equal(MakeRelease.GetReleaseFileContent(helperVersion, fingerprint, RELEASE_REPOSITORY), ReadEntry(archive, MakeRelease.RELEASE_FILE_PATH_IN_WORKSHOP));
        Assert.Contains(modVersion, ReadEntry(archive, MakeRelease.MOD_INFO_PATH_IN_WORKSHOP), StringComparison.Ordinal);
        Assert.Contains(modVersion, ReadEntry(archive, MakeRelease.CLIENT_SCRIPT_PATH_IN_WORKSHOP), StringComparison.Ordinal);
        Assert.Equal(3, archive.Entries.Count);
    }

    [Fact]
    public void AReleaseOfTheModAloneStopsWhenTheLastHelperWasNeverReleased()
    {
        using ReleasesStandIn releases = new("0.9.0", _lastInstaller);
        WriteRepository("0.9.1", "0.9.2", "0.9.2");

        Assert.Throws<ReleaseException>(() => MakeRelease.Make(_rootDirectoryPath, new GitHubRelease(RELEASE_REPOSITORY, "v0.9.2"), releases));
        Assert.False(File.Exists(WorkshopArchiveFilePath));
    }

    [Fact]
    public void WithoutAReleaseTheModNamesNone()
    {
        using ReleasesStandIn releases = new("0.9.1", _lastInstaller);
        WriteRepository("0.9.1", "0.9.2", "0.9.2");

        MakeRelease.Make(_rootDirectoryPath, release: null, releases);

        using ZipArchive archive = ZipFile.OpenRead(WorkshopArchiveFilePath);

        Assert.Equal(MakeRelease.GetReleaseFileContent("0.9.1", string.Empty, string.Empty), ReadEntry(archive, MakeRelease.RELEASE_FILE_PATH_IN_WORKSHOP));
        Assert.False(File.Exists(Path.Combine(_outputDirectoryPath, MakeRelease.INSTALLER_FILE_NAME)));
    }

    [Theory]
    [InlineData("0.9.1", "0.9.2", "0.9.1", "v0.9.2")]
    [InlineData("0.9.1", "0.9.2", "0.9.2", "v0.9.1")]
    [InlineData("0.9.2", "0.9.1", "0.9.1", "v0.9.1")]
    [InlineData("0.10.0", "0.9.9", "0.9.9", "v0.9.9")]
    [InlineData("0.8.0", "0.9", "0.9", "v0.9")]
    public void AReleaseWhoseVersionsDoNotFitTogetherIsRefused(string helperVersion, string modInfoVersion, string clientScriptVersion, string tag)
    {
        using ReleasesStandIn releases = new(helperVersion, _lastInstaller);
        WriteRepository(helperVersion, modInfoVersion, clientScriptVersion);

        Assert.Throws<ReleaseException>(() => MakeRelease.Make(_rootDirectoryPath, new GitHubRelease(RELEASE_REPOSITORY, tag), releases));
        Assert.False(Directory.Exists(_outputDirectoryPath));
    }

    private void WriteRepository(string helperVersion, string modInfoVersion, string clientScriptVersion)
    {
        WriteFile(MakeRelease.BUILD_PROPERTIES_PATH, $"<Version>{helperVersion}</Version>");
        WriteFile($"{MakeRelease.WORKSHOP_PATH}/{MakeRelease.MOD_INFO_PATH_IN_WORKSHOP}", $"id=BetterSaves\nmodversion={modInfoVersion}\n");
        WriteFile($"{MakeRelease.WORKSHOP_PATH}/{MakeRelease.CLIENT_SCRIPT_PATH_IN_WORKSHOP}", $"local MOD_VERSION = \"{clientScriptVersion}\"\n");
        WriteFile($"{MakeRelease.WORKSHOP_PATH}/{MakeRelease.RELEASE_FILE_PATH_IN_WORKSHOP}", MakeRelease.GetReleaseFileContent(helperVersion, string.Empty, string.Empty));
    }

    private void WriteFile(string relativePath, string content)
    {
        string filePath = Path.Combine(_rootDirectoryPath, relativePath);

        Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? _rootDirectoryPath);
        File.WriteAllText(filePath, content);
    }

    private static string ReadEntry(ZipArchive archive, string entryName)
    {
        ZipArchiveEntry? entry = archive.GetEntry(entryName);

        Assert.NotNull(entry);

        using StreamReader reader = new(entry.Open());
        return reader.ReadToEnd();
    }

    private sealed class ReleasesStandIn(string helperVersion, byte[] installer) : HttpMessageHandler
    {
        private readonly string _installerAddress = $"https://github.com/{RELEASE_REPOSITORY}/releases/download/v{helperVersion}/BetterSavesSetup.msi";

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri?.AbsoluteUri == _installerAddress
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(installer) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }
}
