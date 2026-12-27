using System.IO.Compression;
using BetterSaves.Capture;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;

namespace BetterSaves.Tests;

internal sealed class TestWorkspace : IDisposable
{
    public const string GAME_MODE = "Sandbox";
    public const string SAVE_NAME = "TestSave";

    private const string ROOT_DIRECTORY_PREFIX = "better-saves-tests-";
    private const string HOME_DIRECTORY_NAME = "home";
    private const string ZOMBOID_DIRECTORY_NAME = "Zomboid";
    private const int CHANGES_BEFORE_THE_CUT = 2;

    private static readonly TimeSpan LONG_AGO = TimeSpan.FromHours(1);

    public TestWorkspace(BetterSavesOptions? options = null)
    {
        RootPath = Path.Combine(Path.GetTempPath(), ROOT_DIRECTORY_PREFIX + Guid.NewGuid().ToString("N"));
        HomePath = Path.Combine(RootPath, HOME_DIRECTORY_NAME);
        Options = (options ?? new BetterSavesOptions()) with { ZomboidUserPath = Path.Combine(RootPath, ZOMBOID_DIRECTORY_NAME) };
        Paths = BetterSavesPaths.Resolve(HomePath, Options);
        Identity = new SaveIdentity(GAME_MODE, SAVE_NAME);
        Repository = new BackupRepository(Paths, Options, NullLog.Instance, TimeProvider.System);

        Directory.CreateDirectory(HomePath);
        Directory.CreateDirectory(SaveDirectoryPath);
    }

    public string RootPath { get; }

    public string HomePath { get; }

    public BetterSavesOptions Options { get; }

    public BetterSavesPaths Paths { get; }

    public SaveIdentity Identity { get; }

    public BackupRepository Repository { get; }

    public string SaveDirectoryPath => Paths.GetSaveDirectoryPath(Identity);

    public string WriteSaveFile(string relativePath, byte[] content)
    {
        string filePath = Path.Combine(SaveDirectoryPath, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? SaveDirectoryPath);
        File.WriteAllBytes(filePath, content);
        return filePath;
    }

    public void WriteSampleSave(int seed = 1)
    {
        Random random = new(seed);

        WriteSaveFile("map_t.bin", RandomBytes(random, 566));
        WriteSaveFile("map_meta.bin", RandomBytes(random, 300_000));
        WriteSaveFile("players.db", RandomBytes(random, 122_880));
        WriteSaveFile("players.db-journal", []);
        WriteSaveFile("thumb.png", RandomBytes(random, 20_000));

        for (int chunkColumn = 0; chunkColumn < 4; chunkColumn++)
        {
            for (int chunkRow = 0; chunkRow < 25; chunkRow++)
            {
                WriteSaveFile(Path.Combine("map", (1200 + chunkColumn).ToString(), $"{800 + chunkRow}.bin"), RandomBytes(random, 2_000 + random.Next(8_000)));
            }
        }

        Directory.CreateDirectory(Path.Combine(SaveDirectoryPath, "radio", "data"));
    }

    public void MarkEverySaveFileWrittenLongAgo()
    {
        DateTime longAgoUtc = DateTime.UtcNow - LONG_AGO;

        foreach (string filePath in Directory.EnumerateFiles(SaveDirectoryPath, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(filePath, longAgoUtc);
        }
    }

    /// <summary>
    /// Leaves the save half rewritten in staging. The program that did it counts as ended once the caller releases what this returns.
    /// </summary>
    public StagedRestore CutOffRestore(BackupDescriptor backup)
    {
        SaveRestorer cutOffRestorer = new(Paths, Repository, NullLog.Instance)
        {
            AfterRewriteChange = static changeCount =>
            {
                if (changeCount == CHANGES_BEFORE_THE_CUT)
                {
                    throw new SimulatedPowerCutException();
                }
            }
        };
        StagedRestore stagedRestore = cutOffRestorer.Stage(backup, CancellationToken.None);

        Assert.Throws<SimulatedPowerCutException>(() => cutOffRestorer.PutInPlace(stagedRestore, game: null, CancellationToken.None));
        Assert.False(Directory.Exists(SaveDirectoryPath));
        return stagedRestore;
    }

    public static void RemoveIndexFromBackup(string backupFilePath)
    {
        using ZipArchive archive = ZipFile.Open(backupFilePath, ZipArchiveMode.Update);
        ZipArchiveEntry? indexEntry = archive.GetEntry(ArchiveIndex.ARCHIVE_ENTRY_NAME);
        Assert.NotNull(indexEntry);
        indexEntry.Delete();
    }

    public static Dictionary<string, byte[]> ReadTree(string directoryPath)
    {
        Dictionary<string, byte[]> contentByPathMap = new(StringComparer.Ordinal);

        foreach (string filePath in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
        {
            contentByPathMap[Path.GetRelativePath(directoryPath, filePath).Replace('\\', '/')] = File.ReadAllBytes(filePath);
        }

        return contentByPathMap;
    }

    public static void AssertSameTree(Dictionary<string, byte[]> expectedContentMap, Dictionary<string, byte[]> actualContentMap)
    {
        Assert.Equal(expectedContentMap.Keys.Order(StringComparer.Ordinal), actualContentMap.Keys.Order(StringComparer.Ordinal));

        foreach ((string relativePath, byte[] expectedContent) in expectedContentMap)
        {
            Assert.True(expectedContent.AsSpan().SequenceEqual(actualContentMap[relativePath]), $"{relativePath} differs.");
        }
    }

    public static byte[] RandomBytes(Random random, int length)
    {
        byte[] bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(RootPath, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is not worth failing a test for.
        }
    }

    private sealed class SimulatedPowerCutException() : Exception("The power went off, as far as the go-back can tell.");
}
