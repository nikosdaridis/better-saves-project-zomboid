using System.Diagnostics;
using BetterSaves.GameIntegration;
using Microsoft.Win32.SafeHandles;

namespace BetterSaves.Tests.GameIntegration;

public sealed class GameProbeTests
{
    private const string DATABASE_FILE_NAME = "players.db";
    private const string MAP_FILE_NAME = "map_t.bin";
    private const string NO_SUCH_PROCESS_NAME = "better-saves-no-such-game";

    [Fact]
    public void TheProcessThatHoldsADatabaseOfASaveOpenIsFound()
    {
        using TestWorkspace workspace = new();
        string databaseFilePath = workspace.WriteSaveFile(DATABASE_FILE_NAME, [1, 2, 3]);

        Assert.Empty(SaveUsageInspector.FindProcessesWithOpenFiles(workspace.SaveDirectoryPath));

        // The game keeps its databases open the way Java does, letting others read and write.
        using FileStream openDatabase = new(databaseFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        List<FileUserInfo> fileUsers = SaveUsageInspector.FindProcessesWithOpenFiles(workspace.SaveDirectoryPath);

        Assert.Contains(fileUsers, static fileUser => fileUser.ProcessId == Environment.ProcessId);
    }

    [Fact]
    public void ASaveIsOpenForAsLongAsAProgramHasADatabaseOfItOpen()
    {
        using TestWorkspace workspace = new();
        string databaseFilePath = workspace.WriteSaveFile(DATABASE_FILE_NAME, [1, 2, 3]);

        Assert.False(SaveUsageInspector.IsSaveOpen(workspace.SaveDirectoryPath));

        using (new FileStream(databaseFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.True(SaveUsageInspector.IsSaveOpen(workspace.SaveDirectoryPath));
        }

        Assert.False(SaveUsageInspector.IsSaveOpen(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AFileThatTheGameOnlyWritesIsNotAskedAbout()
    {
        using TestWorkspace workspace = new();
        string mapFilePath = workspace.WriteSaveFile(MAP_FILE_NAME, [1, 2, 3]);

        // A file that is asked about would show this program as its user.
        using FileStream openMap = new(mapFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        Assert.Empty(SaveUsageInspector.FindProcessesWithOpenFiles(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void ADatabaseThatNobodyWritesIsNotAskedAbout()
    {
        using TestWorkspace workspace = new();
        string databaseFilePath = workspace.WriteSaveFile(DATABASE_FILE_NAME, [1, 2, 3]);

        using FileStream readDatabase = new(databaseFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        Assert.Empty(SaveUsageInspector.FindProcessesWithOpenFiles(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void TheGameCanDeleteADatabaseWhileTheHelperLooksAtIt()
    {
        using TestWorkspace workspace = new();
        string databaseFilePath = workspace.WriteSaveFile(DATABASE_FILE_NAME, [1, 2, 3]);

        using SafeFileHandle lookingHandle = File.OpenHandle(databaseFilePath, FileMode.Open, FileAccess.Read, SaveUsageInspector.PROBE_SHARE);
        File.Delete(databaseFilePath);

        Assert.False(File.Exists(databaseFilePath));
    }

    [Fact]
    public void AMissingSaveFolderHasNoUsers()
    {
        using TestWorkspace workspace = new();

        Assert.Empty(SaveUsageInspector.FindProcessesWithOpenFiles(Path.Combine(workspace.RootPath, "no-such-folder")));
    }

    [Fact]
    public void ARunningProcessIsFoundByNameAndAMissingOneIsNot()
    {
        using Process currentProcess = Process.GetCurrentProcess();

        GameProcessInfo? foundProcess = GameProcessProbe.Find(currentProcess.ProcessName);

        Assert.NotNull(foundProcess);
        Assert.True(foundProcess.StartedUtc <= DateTimeOffset.UtcNow);
        Assert.Null(GameProcessProbe.Find(NO_SUCH_PROCESS_NAME));
    }
}
