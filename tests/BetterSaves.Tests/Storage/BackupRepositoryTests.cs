using System.IO.Compression;
using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Storage;

namespace BetterSaves.Tests.Storage;

public sealed class BackupRepositoryTests
{
    [Fact]
    public void ABackupHoldsEveryFileAndFolderOfTheSave()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);

        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);

        using ZipArchive archive = ZipFile.OpenRead(backup.FilePath);
        Dictionary<string, byte[]> archivedContentMap = [];

        foreach (ZipArchiveEntry archiveEntry in archive.Entries)
        {
            if (archiveEntry.FullName.EndsWith('/') || archiveEntry.FullName.StartsWith(BackupManifest.ARCHIVE_METADATA_PREFIX, StringComparison.Ordinal))
            {
                continue;
            }

            using Stream entryStream = archiveEntry.Open();
            using MemoryStream content = new();
            entryStream.CopyTo(content);
            archivedContentMap[archiveEntry.FullName] = content.ToArray();
        }

        Assert.Equal(originalContentMap.Count, archivedContentMap.Count);

        foreach ((string relativePath, byte[] originalContent) in originalContentMap)
        {
            Assert.Equal(originalContent, archivedContentMap[relativePath]);
        }

        Assert.NotNull(archive.GetEntry("radio/data/"));
    }

    [Fact]
    public void ABackupDescribesItselfAndPassesItsOwnCheck()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        GameSnapshotInfo game = new() { GameVersion = "42.22.2", CharacterName = "Bob Smith", GameDateText = "Day 4, 14:30", FullSaveDurationMilliseconds = 180 };

        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.FullSave, game, CancellationToken.None);
        BackupVerification verification = BackupVerifier.Verify(backup.FilePath, CancellationToken.None);

        Assert.True(verification.IsValid, verification.Problem);
        Assert.NotNull(verification.Manifest);
        Assert.Equal(TestWorkspace.GAME_MODE, verification.Manifest.GameMode);
        Assert.Equal(TestWorkspace.SAVE_NAME, verification.Manifest.SaveName);
        Assert.Equal(BackupKind.Scheduled, verification.Manifest.Kind);
        Assert.Equal(SaveCompleteness.FullSave, verification.Manifest.Completeness);
        Assert.Equal(105, verification.Manifest.FileCount);
        Assert.Equal(0, verification.Manifest.ChangedDuringCaptureCount);
        Assert.Equal("Bob Smith", verification.Manifest.Game?.CharacterName);
        Assert.Equal(BackupKind.Scheduled, backup.Kind);
        Assert.Equal([backup], workspace.Repository.ListBackups(workspace.Identity));
        Assert.Empty(Directory.EnumerateFiles(workspace.Paths.BackupRootPath, $"*{BackupNaming.PARTIAL_FILE_SUFFIX}", SearchOption.AllDirectories));
    }

    [Fact]
    public void ASaveThatAPlayerPutBackByHandIsBackedUpLikeAnyOther()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        Dictionary<string, byte[]> originalContentMap = TestWorkspace.ReadTree(workspace.SaveDirectoryPath);
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);
        ZipFile.ExtractToDirectory(backup.FilePath, workspace.SaveDirectoryPath);

        BackupDescriptor nextBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        BackupVerification verification = BackupVerifier.Verify(nextBackup.FilePath, CancellationToken.None);

        Assert.True(verification.IsValid, verification.Problem);
        Assert.Equal(originalContentMap.Count, verification.Manifest?.FileCount);
    }

    [Fact]
    public void ADamagedArchiveIsFound()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);

        // Random content does not compress, so the middle of the archive is file data.
        byte[] archiveBytes = File.ReadAllBytes(backup.FilePath);
        archiveBytes[archiveBytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(backup.FilePath, archiveBytes);

        BackupVerification verification = BackupVerifier.Verify(backup.FilePath, CancellationToken.None);

        Assert.False(verification.IsValid);
        Assert.NotNull(verification.Problem);
    }

    [Fact]
    public void ATruncatedArchiveIsFound()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);

        using (FileStream archiveFile = new(backup.FilePath, FileMode.Open, FileAccess.Write))
        {
            archiveFile.SetLength(archiveFile.Length / 2);
        }

        Assert.False(BackupVerifier.Verify(backup.FilePath, CancellationToken.None).IsValid);
    }

    [Fact]
    public void OldBackupsAreRemovedOnlyPastTheConfiguredCount()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { MaxBackupCount = 3, DailyBackupCount = 0 });
        workspace.WriteSampleSave();
        List<BackupDescriptor> createdBackups = [];

        for (int backupIndex = 0; backupIndex < 5; backupIndex++)
        {
            createdBackups.Add(workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.HotSave, null, CancellationToken.None));
        }

        List<BackupDescriptor> remainingBackups = workspace.Repository.ListBackups(workspace.Identity);

        // Backups made in the same second differ by their sequence number, and the newest three stay.
        Assert.Equal(
            [createdBackups[4].FileName, createdBackups[3].FileName, createdBackups[2].FileName],
            remainingBackups.ConvertAll(static backup => backup.FileName));
        Assert.False(File.Exists(createdBackups[0].FilePath));
        Assert.False(File.Exists(createdBackups[1].FilePath));
    }

    [Fact]
    public void TheBackupsFromBeforeABiteStayAlsoAfterTheWatcherHasStartedAgain()
    {
        GameSnapshotInfo healthy = new() { CharacterName = "Bob Smith" };
        GameSnapshotInfo bitten = healthy with { Infection = CharacterInfection.Bite };

        using TestWorkspace workspace = new(new BetterSavesOptions { MaxBackupCount = 2, DailyBackupCount = 0 });
        workspace.WriteSaveFile("map_t.bin", [1, 2, 3]);
        List<string> healthyFileNames = CreateBackups(workspace, workspace.Repository, healthy, count: 2);
        CreateBackups(workspace, workspace.Repository, bitten, count: 3);

        Assert.Equal(4, workspace.Repository.ListBackups(workspace.Identity).Count);

        BackupRepository repositoryOfTheNextStart = new(workspace.Paths, workspace.Options, NullLog.Instance, TimeProvider.System);
        List<string> bittenFileNames = CreateBackups(workspace, repositoryOfTheNextStart, bitten, count: 2);

        Assert.Equal(
            [.. bittenFileNames.AsEnumerable().Reverse(), .. healthyFileNames.AsEnumerable().Reverse()],
            workspace.Repository.ListBackups(workspace.Identity).ConvertAll(static backup => backup.FileName));
    }

    [Theory]
    [InlineData(CharacterInfection.Bite, 101.4, CharacterInfection.Bite)]

    // Back in an earlier hour, as after a go back or with a new character, the infection is another one.
    [InlineData(CharacterInfection.Bite, 101.3, CharacterInfection.Hidden)]
    [InlineData(CharacterInfection.Bite, null, CharacterInfection.Hidden)]
    [InlineData(CharacterInfection.Hidden, 101.5, CharacterInfection.Hidden)]
    [InlineData(null, 101.5, CharacterInfection.Hidden)]
    public void AnInfectionOfAHealedBiteIsStillWrittenDownAsABite(CharacterInfection? infectionBefore, double? hoursSurvived, CharacterInfection expectedInfection)
    {
        using TestWorkspace workspace = new();
        workspace.WriteSaveFile("map_t.bin", [1, 2, 3]);
        CreateBackups(workspace, workspace.Repository, new GameSnapshotInfo { HoursSurvived = 101.4, Infection = infectionBefore }, count: 1);

        BackupDescriptor backup = workspace.Repository.CreateBackup(
            workspace.Identity,
            BackupKind.Scheduled,
            SaveCompleteness.Live,
            new GameSnapshotInfo { HoursSurvived = hoursSurvived, Infection = CharacterInfection.Hidden },
            CancellationToken.None);

        Assert.Equal(expectedInfection, BackupVerifier.TryReadManifest(backup.FilePath)?.Game?.Infection);
    }

    [Fact]
    public void WhatABackupSaysAboutTheGameIsAskedOnceEverythingIsCopied()
    {
        byte[] copiedContent = [1, 2, 3];

        using TestWorkspace workspace = new();
        workspace.WriteSaveFile("map_t.bin", copiedContent);

        BackupDescriptor backup = workspace.Repository.CreateBackup(
            workspace.Identity,
            BackupKind.Manual,
            SaveCompleteness.Live,
            new GameSnapshotInfo { GameDateText = "Day 4, 14:30", PlayerState = PlayerState.Alive },
            CancellationToken.None,
            game =>
            {
                workspace.WriteSaveFile("map_t.bin", [4, 5, 6]);
                return game is null ? null : game with { PlayerState = PlayerState.Dead };
            });

        using ZipArchive archive = ZipFile.OpenRead(backup.FilePath);
        ZipArchiveEntry? copiedEntry = archive.GetEntry("map_t.bin");
        Assert.NotNull(copiedEntry);
        using Stream copiedStream = copiedEntry.Open();
        using MemoryStream archivedContent = new();
        copiedStream.CopyTo(archivedContent);

        Assert.Equal(copiedContent, archivedContent.ToArray());
        Assert.Equal(new GameSnapshotInfo { GameDateText = "Day 4, 14:30", PlayerState = PlayerState.Dead }, BackupVerifier.TryReadManifest(backup.FilePath)?.Game);
    }

    [Fact]
    public void ABackupThatIsCalledOffOnceItIsCopiedLeavesTheOlderOnesAsTheyWere()
    {
        using TestWorkspace workspace = new(new BetterSavesOptions { MaxBackupCount = 1, DailyBackupCount = 0 });
        workspace.WriteSampleSave();
        BackupDescriptor olderBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.Live, null, CancellationToken.None);

        Assert.Throws<InvalidOperationException>(() => workspace.Repository.CreateBackup(
            workspace.Identity,
            BackupKind.Scheduled,
            SaveCompleteness.Live,
            game: null,
            CancellationToken.None,
            static _ => throw new InvalidOperationException()));

        Assert.Equal([olderBackup.FilePath], Directory.EnumerateFiles(workspace.Paths.GetBackupDirectoryPath(workspace.Identity)));

        BackupDescriptor newerBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.Live, null, CancellationToken.None);

        Assert.True(BackupVerifier.Verify(newerBackup.FilePath, CancellationToken.None).IsValid);
        Assert.Equal([newerBackup], workspace.Repository.ListBackups(workspace.Identity));
    }

    [Fact]
    public void UnfinishedArchivesAreRemovedAndNeverListed()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        string unfinishedFilePath = Path.Combine(
            workspace.Paths.GetBackupDirectoryPath(workspace.Identity),
            BackupNaming.BuildFileName(DateTime.Now.AddMinutes(1), BackupKind.Scheduled, SaveCompleteness.HotSave) + BackupNaming.PARTIAL_FILE_SUFFIX);
        File.WriteAllBytes(unfinishedFilePath, [1, 2, 3]);

        Assert.Equal([backup], workspace.Repository.ListBackups(workspace.Identity));
        Assert.Equal(1, workspace.Repository.DeleteUnfinishedBackups());
        Assert.False(File.Exists(unfinishedFilePath));
        Assert.True(File.Exists(backup.FilePath));
    }

    [Fact]
    public void TwoBackupsOfOneSecondAreListedNewestFirstWhateverTheirNamesSay()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupRepository repository = new(workspace.Paths, workspace.Options, NullLog.Instance, new StoppedClock(DateTimeOffset.UtcNow));

        // By their names alone the scheduled one would come first, as its name sorts after the manual one's.
        BackupDescriptor olderBackup = repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.Closed, null, CancellationToken.None);
        BackupDescriptor newerBackup = repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);

        Assert.Equal(olderBackup.CreatedLocal, newerBackup.CreatedLocal);
        Assert.Equal([newerBackup, olderBackup], repository.ListBackups(workspace.Identity));
    }

    [Fact]
    public void AMissingSaveIsAnErrorAndLeavesNothingBehind()
    {
        using TestWorkspace workspace = new();
        SaveIdentity missingIdentity = new(TestWorkspace.GAME_MODE, "NoSuchSave");

        Assert.Throws<DirectoryNotFoundException>(() =>
            workspace.Repository.CreateBackup(missingIdentity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None));
        Assert.False(Directory.Exists(workspace.Paths.GetBackupDirectoryPath(missingIdentity)));
    }

    private static List<string> CreateBackups(TestWorkspace workspace, BackupRepository repository, GameSnapshotInfo game, int count)
    {
        List<string> fileNames = new(count);

        for (int backupIndex = 0; backupIndex < count; backupIndex++)
        {
            fileNames.Add(repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.Live, game, CancellationToken.None).FileName);
        }

        return fileNames;
    }

    private sealed class StoppedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
