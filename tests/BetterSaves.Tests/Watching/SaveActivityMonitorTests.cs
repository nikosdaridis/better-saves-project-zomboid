using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Watching;

namespace BetterSaves.Tests.Watching;

public sealed class SaveActivityMonitorTests : IDisposable
{
    private const string SUBDIRECTORY_NAME = "map";

    private readonly TestWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void AFolderWhoseOwnTimeChangesIsNoChangeOfItsSave()
    {
        SaveIdentity saveWithADotInItsName = new(TestWorkspace.GAME_MODE, "Dr. Smith");
        string saveDirectoryPath = _workspace.Paths.GetSaveDirectoryPath(saveWithADotInItsName);
        string subdirectoryPath = Path.Combine(saveDirectoryPath, SUBDIRECTORY_NAME);
        Directory.CreateDirectory(subdirectoryPath);

        Assert.Null(FindActivityAfter(saveWithADotInItsName, () =>
        {
            Directory.SetLastWriteTimeUtc(subdirectoryPath, DateTime.UtcNow);
            Directory.SetLastWriteTimeUtc(saveDirectoryPath, DateTime.UtcNow);
        }));
    }

    [Theory]
    [InlineData("map/1.bin")]
    [InlineData("map/1")]
    public void AFileThatIsWrittenIsAChangeOfItsSave(string relativePath)
    {
        string filePath = _workspace.WriteSaveFile(relativePath, [1, 2, 3]);

        Assert.NotNull(FindActivityAfter(_workspace.Identity, () => File.WriteAllBytes(filePath, [4, 5, 6])));
    }

    [Fact]
    public void AFolderThatIsRenamedIsAChangeOfItsSave()
    {
        string subdirectoryPath = Path.Combine(_workspace.SaveDirectoryPath, SUBDIRECTORY_NAME);
        Directory.CreateDirectory(subdirectoryPath);

        Assert.NotNull(FindActivityAfter(_workspace.Identity, () => Directory.Move(subdirectoryPath, subdirectoryPath + "_old")));
    }

    /// <summary>
    /// Windows reports in order, so everything before the later save was heard once that save is heard.
    /// </summary>
    private DateTimeOffset? FindActivityAfter(SaveIdentity identity, Action change)
    {
        SaveIdentity laterSave = new(TestWorkspace.GAME_MODE, "LaterSave");

        using SaveActivityMonitor monitor = new(_workspace.Paths.SavesRootPath, static () => { }, NullLog.Instance, TimeProvider.System);

        change();
        Directory.CreateDirectory(_workspace.Paths.GetSaveDirectoryPath(laterSave));
        Waiting.Until(() => monitor.GetLastActivityUtc(laterSave) is not null, "The later save was not heard.");

        return monitor.GetLastActivityUtc(identity);
    }
}
