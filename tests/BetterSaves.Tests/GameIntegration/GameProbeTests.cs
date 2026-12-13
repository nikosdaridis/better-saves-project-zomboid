using System.Diagnostics;
using BetterSaves.GameIntegration;

namespace BetterSaves.Tests.GameIntegration;

public sealed class GameProbeTests
{
    private const string DATABASE_FILE_NAME = "players.db";
    private const string NO_SUCH_PROCESS_NAME = "better-saves-no-such-game";

    [Fact]
    public void TheProcessThatHoldsAFileOfASaveOpenIsFound()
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
