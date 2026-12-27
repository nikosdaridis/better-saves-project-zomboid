using BetterSaves.Infrastructure;

namespace BetterSaves.Tests.Infrastructure;

/// <summary>
/// Only what Windows refuses can be tested here, since anything else would end up in the Recycle Bin of whoever runs the tests.
/// </summary>
public sealed class RecycleBinTests : IDisposable
{
    private readonly TestWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void AFileThatIsNotThereIsAnErrorAndNoOtherFileIsMoved()
    {
        string filePath = _workspace.WriteSaveFile("backup.zip", [1, 2, 3]);

        Assert.Throws<IOException>(() => new WindowsRecycleBin().Move([filePath, filePath + ".missing"]));

        Assert.True(File.Exists(filePath));
    }

    [Fact]
    public void AFileThatAProgramHasOpenIsAnErrorAndStaysWhereItIs()
    {
        string filePath = _workspace.WriteSaveFile("backup.zip", [1, 2, 3]);

        using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<IOException>(() => new WindowsRecycleBin().Move([filePath]));
        }

        Assert.True(File.Exists(filePath));
    }
}
