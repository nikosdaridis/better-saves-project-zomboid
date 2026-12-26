using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BetterSaves.Scripts;

internal static class MakeRelease
{
    public const string OUTPUT_PATH = "artifacts/release";
    public const string INSTALLER_FILE_NAME = "BetterSavesSetup.msi";
    public const string WORKSHOP_ARCHIVE_FILE_NAME = "BetterSavesWorkshop.zip";
    public const string BUILD_PROPERTIES_PATH = "Directory.Build.props";
    public const string WORKSHOP_PATH = "workshop";
    public const string MOD_INFO_PATH_IN_WORKSHOP = MOD_PATH_IN_WORKSHOP + "/42/mod.info";
    public const string CLIENT_SCRIPT_PATH_IN_WORKSHOP = MOD_PATH_IN_WORKSHOP + "/42/media/lua/client/BetterSaves/BetterSavesClient.lua";
    public const string RELEASE_FILE_PATH_IN_WORKSHOP = MOD_PATH_IN_WORKSHOP + "/common/Setup/release.txt";
    public const string HELPER_VERSION_KEY = "helperVersion";
    public const string HELPER_FINGERPRINT_KEY = "helperSha256";
    public const string REPOSITORY_KEY = "repository";

    private const string USAGE = "Usage: dotnet run scripts/MakeRelease.cs [-- <owner/name> <tag>]";
    private const string SCRIPT_DIRECTORY_KEY = "EntryPointFileDirectoryPath";
    private const string MOD_PATH_IN_WORKSHOP = "BetterSaves/Contents/mods/BetterSaves";
    private const string COMMAND_LINE_PROJECT_PATH = "src/BetterSaves.Cli";
    private const string WATCHER_PROJECT_PATH = "src/BetterSaves.Watcher";
    private const string INSTALLER_PROJECT_PATH = "installer";
    private const string PROGRAMS_BUILD_PATH = "build/programs";
    private const string INSTALLER_BUILD_PATH = "build/installer";
    private const string RUNTIME_IDENTIFIER = "win-x64";
    private const string TAG_PREFIX = "v";
    private const string VERSION_PATTERN = @"(\d+\.\d+\.\d+)";
    private const string BUILD_VERSION_PATTERN = "<Version>" + VERSION_PATTERN + "</Version>";
    private const string MOD_INFO_VERSION_PATTERN = "^modversion=" + VERSION_PATTERN + @"\r?$";
    private const string CLIENT_SCRIPT_VERSION_PATTERN = "^local MOD_VERSION = \"" + VERSION_PATTERN + "\"";

    private static int Main(string[] arguments)
    {
        try
        {
            GitHubRelease? release = arguments switch
            {
                [] => null,
                [string repository, string tag] => new GitHubRelease(repository, tag),
                _ => throw new ReleaseException(USAGE)
            };
            string rootDirectoryPath = Path.GetDirectoryName(AppContext.GetData(SCRIPT_DIRECTORY_KEY) as string) ?? throw new ReleaseException(USAGE);

            using SocketsHttpHandler messageHandler = new();
            Make(rootDirectoryPath, release, messageHandler);
            return 0;
        }
        catch (ReleaseException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    /// <summary>
    /// Without a release the mod names none, so it offers no update of the helper.
    /// </summary>
    public static void Make(string rootDirectoryPath, GitHubRelease? release, HttpMessageHandler messageHandler)
    {
        (Version modVersion, Version helperVersion) = ReadVersions(rootDirectoryPath, release?.Tag);
        string outputDirectoryPath = Path.GetFullPath(OUTPUT_PATH, rootDirectoryPath);
        string installerFilePath = Path.Combine(outputDirectoryPath, INSTALLER_FILE_NAME);

        if (Directory.Exists(outputDirectoryPath))
        {
            Directory.Delete(outputDirectoryPath, recursive: true);
        }

        Directory.CreateDirectory(outputDirectoryPath);

        if (modVersion == helperVersion)
        {
            BuildInstaller(rootDirectoryPath, outputDirectoryPath, installerFilePath);
        }
        else if (release is not null)
        {
            FetchInstaller(release.Repository, helperVersion, installerFilePath, messageHandler);
        }

        string releaseFileContent = release is null
            ? GetReleaseFileContent(helperVersion.ToString(), helperFingerprint: string.Empty, repository: string.Empty)
            : GetReleaseFileContent(helperVersion.ToString(), Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(installerFilePath))), release.Repository);

        PackWorkshopFolder(Path.GetFullPath(WORKSHOP_PATH, rootDirectoryPath), Path.Combine(outputDirectoryPath, WORKSHOP_ARCHIVE_FILE_NAME), releaseFileContent);
        Console.WriteLine($"Mod {modVersion} with helper {helperVersion} is in {outputDirectoryPath}");
    }

    public static string GetReleaseFileContent(string helperVersion, string helperFingerprint, string repository) =>
        $"{HELPER_VERSION_KEY}={helperVersion}\n{HELPER_FINGERPRINT_KEY}={helperFingerprint}\n{REPOSITORY_KEY}={repository}\n";

    private static (Version ModVersion, Version HelperVersion) ReadVersions(string rootDirectoryPath, string? tag)
    {
        Version helperVersion = ReadVersion(Path.Combine(rootDirectoryPath, BUILD_PROPERTIES_PATH), BUILD_VERSION_PATTERN);
        Version modVersion = ReadVersion(Path.Combine(rootDirectoryPath, WORKSHOP_PATH, MOD_INFO_PATH_IN_WORKSHOP), MOD_INFO_VERSION_PATTERN);
        Version clientScriptVersion = ReadVersion(Path.Combine(rootDirectoryPath, WORKSHOP_PATH, CLIENT_SCRIPT_PATH_IN_WORKSHOP), CLIENT_SCRIPT_VERSION_PATTERN);

        if (clientScriptVersion != modVersion)
        {
            throw new ReleaseException($"mod.info says {modVersion} and the mod's script says {clientScriptVersion}.");
        }

        if (tag is not null && tag != TAG_PREFIX + modVersion)
        {
            throw new ReleaseException($"The tag must be {TAG_PREFIX}{modVersion}, not {tag}.");
        }

        if (modVersion < helperVersion)
        {
            throw new ReleaseException($"The mod is at {modVersion} and the helper is at {helperVersion}. A new helper needs a new version of the mod, which names it.");
        }

        return (modVersion, helperVersion);
    }

    private static Version ReadVersion(string filePath, string pattern) =>
        Regex.Matches(File.ReadAllText(filePath), pattern, RegexOptions.Multiline) is [Match match]
            ? Version.Parse(match.Groups[1].ValueSpan)
            : throw new ReleaseException($"{filePath} must name one version such as 1.2.0.");

    private static void BuildInstaller(string rootDirectoryPath, string outputDirectoryPath, string installerFilePath)
    {
        string programsDirectoryPath = Path.GetFullPath(PROGRAMS_BUILD_PATH, outputDirectoryPath);
        string installerBuildDirectoryPath = Path.GetFullPath(INSTALLER_BUILD_PATH, outputDirectoryPath);

        PublishProgram(Path.GetFullPath(COMMAND_LINE_PROJECT_PATH, rootDirectoryPath), programsDirectoryPath);
        PublishProgram(Path.GetFullPath(WATCHER_PROJECT_PATH, rootDirectoryPath), programsDirectoryPath);
        RunDotnet(["build", Path.GetFullPath(INSTALLER_PROJECT_PATH, rootDirectoryPath), "--configuration", "Release", "--output", installerBuildDirectoryPath, $"-p:ProgramsDirectory={programsDirectoryPath}"]);

        File.Copy(Path.Combine(installerBuildDirectoryPath, INSTALLER_FILE_NAME), installerFilePath);
    }

    private static void PublishProgram(string projectDirectoryPath, string programsDirectoryPath) =>
        RunDotnet(["publish", projectDirectoryPath, "--configuration", "Release", "--runtime", RUNTIME_IDENTIFIER, "--output", programsDirectoryPath]);

    private static void RunDotnet(string[] arguments)
    {
        Console.WriteLine($"> dotnet {string.Join(' ', arguments)}");
        ProcessExitStatus exitStatus = Process.Run("dotnet", arguments);

        if (exitStatus.ExitCode != 0)
        {
            throw new ReleaseException($"dotnet {arguments[0]} failed with exit code {exitStatus.ExitCode}.");
        }
    }

    private static void FetchInstaller(string repository, Version helperVersion, string installerFilePath, HttpMessageHandler messageHandler)
    {
        string address = $"https://github.com/{repository}/releases/download/{TAG_PREFIX}{helperVersion}/{INSTALLER_FILE_NAME}";
        Console.WriteLine($"> fetch {address}");

        using HttpClient client = new(messageHandler, disposeHandler: false);
        using HttpRequestMessage request = new(HttpMethod.Get, address);

        try
        {
            using HttpResponseMessage response = client.Send(request);
            using Stream installer = response.EnsureSuccessStatusCode().Content.ReadAsStream();
            using FileStream installerFile = File.Create(installerFilePath);
            installer.CopyTo(installerFile);
        }
        catch (HttpRequestException exception)
        {
            throw new ReleaseException($"The installer of helper {helperVersion} could not be fetched. {exception.Message}");
        }
    }

    private static void PackWorkshopFolder(string workshopDirectoryPath, string archiveFilePath, string releaseFileContent)
    {
        using ZipArchive archive = ZipFile.Open(archiveFilePath, ZipArchiveMode.Create);

        foreach (string filePath in Directory.EnumerateFiles(workshopDirectoryPath, "*", SearchOption.AllDirectories))
        {
            string entryName = Path.GetRelativePath(workshopDirectoryPath, filePath).Replace('\\', '/');

            if (entryName != RELEASE_FILE_PATH_IN_WORKSHOP)
            {
                archive.CreateEntryFromFile(filePath, entryName);
            }
        }

        using StreamWriter releaseFile = new(archive.CreateEntry(RELEASE_FILE_PATH_IN_WORKSHOP).Open());
        releaseFile.Write(releaseFileContent);
    }
}

internal sealed record GitHubRelease(string Repository, string Tag);

internal sealed class ReleaseException(string message) : Exception(message);
