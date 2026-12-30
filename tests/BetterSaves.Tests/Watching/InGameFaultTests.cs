using System.IO.Compression;
using BetterSaves.Capture;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;
using BetterSaves.Tests.GameIntegration;
using MoonSharp.Interpreter;
using static BetterSaves.Tests.TestWorkspace;

namespace BetterSaves.Tests.Watching;

/// <summary>
/// The helper and the mod together, with one thing that goes wrong in each test.
/// </summary>
public sealed class InGameFaultTests
{
    private const string FULL_SAVED_FILE_NAME = "gos_farming.bin";
    private const string CHUNK_PATH = "map/1200/800.bin";
    private const string BUSY_FILE_NAME = "chunkdata_busy.bin";
    private const string PROTECTED_HEALTH = "protected";
    private const string FAILED_STAGE = "failed";

    // The helper version that BetterSavesClient.lua asks for.
    private const string REQUIRED_WATCHER_VERSION = "0.1.0";

    // Written one after another, so each stays the same long enough to be read twice.
    private const int BUSY_FILE_COUNT = 40;

    private static readonly TimeSpan SHORT_QUIET_WAIT = TimeSpan.FromSeconds(1);

    // On a slow computer the writer itself pauses for seconds.
    private static readonly TimeSpan UNREACHED_QUIET = TimeSpan.FromMinutes(1);

    [Fact]
    public void ADamagedBackupIsRefusedWithAReasonAndThePlayerStaysInTheGame()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = StartGame(workspace);
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        BackupDescriptor backup = WaitForListedBackup(workspace, game, watcher);
        DamagePackedFile(backup.FilePath, CHUNK_PATH);

        // Only what differs from the backup is unpacked at once.
        workspace.WriteSaveFile(CHUNK_PATH, [9, 9, 9]);
        Dictionary<string, byte[]> playedContentMap = ReadTree(workspace.SaveDirectoryPath);

        Assert.True(game.Mod.Restore(workspace.Identity.ToString(), backup.FileName).WasAsked);

        Assert.Equal("That backup is damaged and was not restored. Pick another one.", WaitForFailure(game, watcher));
        Assert.Equal(0, game.Mod.ExitToMenuCallCount);
        AssertSameTree(playedContentMap, ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void ABackupThatProvesDamagedOnlyAtTheLastStepLeavesTheSaveAsTheGameWroteIt()
    {
        byte[] contentOfTheLastSaveOnTheWayOut = [8, 8, 8];

        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();

        // The files that did not change since the backup are not unpacked before the game lets go of the save.
        workspace.MarkEverySaveFileWrittenLongAgo();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        DamagePackedFile(backup.FilePath, CHUNK_PATH);
        Dictionary<string, byte[]> playedContentMap = ReadTree(workspace.SaveDirectoryPath);
        playedContentMap[CHUNK_PATH] = contentOfTheLastSaveOnTheWayOut;
        using SimulatedGame game = StartGame(workspace);
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        WaitForListedBackup(workspace, game, watcher);

        using (GameStandIn.OpenDatabase(workspace))
        {
            Assert.True(game.Mod.Restore(workspace.Identity.ToString(), backup.FileName).WasAsked);
            Waiting.Until(
                () => game.Mod.ExitToMenuCallCount == 1,
                $"The mod never sent the game to its main menu. It says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");
            workspace.WriteSaveFile(CHUNK_PATH, contentOfTheLastSaveOnTheWayOut);
        }

        game.EnterMainMenu();

        Assert.StartsWith($"Not restored: {backup.FileName} is damaged", WaitForFailure(game, watcher), StringComparison.Ordinal);
        Assert.Empty(game.Mod.LoadedSaves);
        AssertSameTree(playedContentMap, ReadTree(workspace.SaveDirectoryPath));
        Assert.False(Directory.Exists(workspace.Paths.RestoreStagingRootPath));
    }

    [Fact]
    public void AHelperThatWasEndedInTheMiddleOfAGoBackSaysSoOnceItIsBack()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        workspace.WriteSaveFile(CHUNK_PATH, [9, 9, 9]);
        Dictionary<string, byte[]> playedContentMap = ReadTree(workspace.SaveDirectoryPath);
        ModChannel channel = new(workspace.Paths.ModChannelDirectoryPath);
        using SimulatedGame game = new(workspace);
        game.EnterMainMenu();
        Announce(channel, commandId: 0, ModCommandState.None);
        Waiting.Until(() => game.Mod.GetHealth() == PROTECTED_HEALTH, "The mod never saw the helper.");
        Assert.True(game.Mod.Restore(workspace.Identity.ToString(), backup.FileName).WasAsked);
        long commandId = channel.TryReadCommand()?.CommandId ?? 0;
        Announce(channel, commandId, ModCommandState.Working);

        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);

        Assert.Equal("Better Saves was restarted before it had finished. Nothing was changed. Try again.", WaitForFailure(game, watcher));
        watcher.WaitForBackups(2);
        AssertSameTree(playedContentMap, ReadTree(workspace.SaveDirectoryPath));
    }

    [Fact]
    public void AGameThatCannotSaveItselfStillGetsABackupThatSaysSo()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.IsPlayerAsleep = true;
        game.Mod.OnSaveGame = static () => throw new ScriptRuntimeException("the disk is full");
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);

        BackupDescriptor backup = WaitForListedBackup(workspace, game, watcher);

        Assert.Equal(SaveCompleteness.HotSave, backup.Completeness);
        Assert.True(BackupVerifier.Verify(backup.FilePath, CancellationToken.None).IsValid);
        Assert.Contains("the disk is full", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void ASaveThatTheHelperHasNotSeenYetIsAnsweredWithThat()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = new(workspace);
        game.Mod.SaveName = "NotOnTheDiskYet";
        game.Start();
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST);
        Waiting.Until(() => game.Mod.BackUpNow().WasAsked, "The mod never took the wish for a backup.");

        Assert.Equal("Better Saves does not know this save yet. Try again in a moment.", WaitForFailure(game, watcher));
    }

    [Fact]
    public void AnotherBackupFolderInTheSettingsFileIsUsedFromThenOn()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SimulatedGame game = StartGame(workspace);
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST, usesSettingsFile: true);
        BackupDescriptor firstBackup = WaitForListedBackup(workspace, game, watcher);
        BetterSavesOptions movedOptions = workspace.Options with { BackupRootPath = Path.Combine(workspace.RootPath, "AnotherDrive") };
        BackupRepository movedRepository = new(BetterSavesPaths.Resolve(workspace.HomePath, movedOptions), movedOptions, NullLog.Instance, TimeProvider.System);

        SettingsFile.Save(workspace, movedOptions);

        BackupDescriptor movedBackup = Waiting.For(
            () => movedRepository.ListBackups(workspace.Identity) is [BackupDescriptor newestBackup, ..] ? newestBackup : null,
            $"No backup came into the new folder. The watcher's log:{Environment.NewLine}{watcher.Log}");
        Waiting.Until(
            () => game.Mod.GetBackups(workspace.Identity.ToString()) is [ModBackupRow onlyRow] && onlyRow.File == movedBackup.FileName,
            $"The game never got the list of the new folder. The watcher's log:{Environment.NewLine}{watcher.Log}");
        Assert.Equal([firstBackup], workspace.Repository.ListBackups(workspace.Identity));
    }

    [Fact]
    public void ASaveThatIsWrittenToWithoutAPauseIsBackedUpAllTheSame()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        using SaveWriterLoop writes = new(workspace, BUSY_FILE_NAME, fileCount: BUSY_FILE_COUNT);
        using SimulatedGame game = StartGame(workspace);
        using RunningWatcher watcher = new(workspace, WatcherTestTimings.FAST with { QuietBeforeCapture = UNREACHED_QUIET, QuietWaitTimeout = SHORT_QUIET_WAIT });

        BackupDescriptor backup = watcher.WaitForBackups(1)[^1];

        Assert.True(BackupVerifier.Verify(backup.FilePath, CancellationToken.None).IsValid);
        Assert.Contains("was written to without a pause", watcher.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void ACutOffGoBackThatCannotBeReadAtTheStartIsFinishedOnceItCan()
    {
        using TestWorkspace workspace = CreateWorkspaceWithARunningGame();
        Dictionary<string, byte[]> backedUpContentMap = ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        workspace.WriteSaveFile(CHUNK_PATH, [9, 9, 9]);
        StagedRestore cutOffRestore = workspace.CutOffRestore(backup);
        cutOffRestore.Release();
        FileStream heldMarker = new(Path.Combine(cutOffRestore.StagingDirectoryPath, "restore.txt"), FileMode.Open, FileAccess.Read, FileShare.None);
        RunningWatcher watcher;

        using (heldMarker)
        {
            watcher = new RunningWatcher(workspace, WatcherTestTimings.FAST);
            Waiting.Until(
                () => watcher.Log.Contains("What an earlier run left unfinished could not be cleaned up", StringComparison.Ordinal),
                "The watcher never said that the clean-up did not work.");
        }

        using (watcher)
        {
            Waiting.Until(() => Directory.Exists(workspace.SaveDirectoryPath), $"The save never came back. The watcher's log:{Environment.NewLine}{watcher.Log}");
            AssertSameTree(backedUpContentMap, ReadTree(workspace.SaveDirectoryPath));
        }
    }

    private static TestWorkspace CreateWorkspaceWithARunningGame()
    {
        TestWorkspace workspace = new(new BetterSavesOptions { GameProcessName = GameStandIn.GetProcessName() });
        workspace.WriteSampleSave();
        return workspace;
    }

    private static SimulatedGame StartGame(TestWorkspace workspace)
    {
        SimulatedGame game = new(workspace);
        game.Mod.OnSaveGame = () => GameStandIn.WriteFullSave(workspace, FULL_SAVED_FILE_NAME, [5, 5, 5]);
        game.Start();
        return game;
    }

    /// <summary>
    /// The helper has read the newest backup to the end by then, so a test may change its file.
    /// </summary>
    private static BackupDescriptor WaitForListedBackup(TestWorkspace workspace, SimulatedGame game, RunningWatcher watcher)
    {
        BackupDescriptor backup = watcher.WaitForBackups(1)[0];
        Waiting.Until(
            () => game.Mod.GetBackups(workspace.Identity.ToString()).Exists(row => row.File == backup.FileName),
            $"The mod never had the backup in its list. The watcher's log:{Environment.NewLine}{watcher.Log}");
        return backup;
    }

    private static string WaitForFailure(SimulatedGame game, RunningWatcher watcher) => Waiting.For(
        () => game.Mod.GetActivity() is { Stage: FAILED_STAGE } activity ? activity.Text : null,
        $"The player never heard that it did not work. The mod says: {game.Mod.GetActivity()}. The watcher's log:{Environment.NewLine}{watcher.Log}");

    private static void Announce(ModChannel channel, long commandId, ModCommandState commandState) =>
        Assert.True(channel.TryWriteAnnouncement(new WatcherAnnouncement
        {
            WatcherVersion = REQUIRED_WATCHER_VERSION,
            HeartbeatUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Settings = new BetterSavesOptions(),
            CommandId = commandId,
            CommandState = commandState,
            CommandText = string.Empty
        }));

    private static void DamagePackedFile(string backupFilePath, string relativePath)
    {
        IndexedEntry packedFile;

        using (ZipArchive archive = ZipFile.OpenRead(backupFilePath))
        {
            ZipArchiveEntry? indexEntry = archive.GetEntry(ArchiveIndex.ARCHIVE_ENTRY_NAME);
            Assert.NotNull(indexEntry);
            packedFile = ArchiveIndex.Read(indexEntry).CreatePathMap()[relativePath];
        }

        ArchiveAssert.FlipByte(backupFilePath, packedFile.EntryOffset + packedFile.File.HeaderLength + (packedFile.File.CompressedLength / 2));
    }
}
