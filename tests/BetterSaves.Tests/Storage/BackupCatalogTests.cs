using BetterSaves.Domain;
using BetterSaves.Storage;

namespace BetterSaves.Tests.Storage;

public sealed class BackupCatalogTests
{
    private const string OTHER_SAVE_NAME = "AnotherSave";

    [Fact]
    public void EveryBackupOfEverySaveIsListedWithWhatItsManifestSays()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        SaveIdentity otherIdentity = new(TestWorkspace.GAME_MODE, OTHER_SAVE_NAME);
        WriteSmallSave(workspace, otherIdentity);
        GameSnapshotInfo game = new() { GameDateText = "1993-07-21 09:40", CharacterName = "Jane Doe", PlayerState = PlayerState.Dead };

        // Two backups of one second are told apart by a number at the end of the name, which needs the rest of the name to be the same.
        BackupDescriptor olderBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.HotSave, game, CancellationToken.None);
        BackupDescriptor newerBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.HotSave, null, CancellationToken.None);
        BackupDescriptor otherBackup = workspace.Repository.CreateBackup(otherIdentity, BackupKind.SessionEnd, SaveCompleteness.Closed, null, CancellationToken.None);

        List<BackupListing> listings = new BackupCatalog().List(workspace.Repository, TimeZoneInfo.Local);

        // Saves come in name order, and the backups of a save newest first.
        Assert.Equal([otherBackup, newerBackup, olderBackup], listings.ConvertAll(static listing => listing.Backup));
        Assert.Equal(game, listings[2].Game);
        Assert.Null(listings[1].Game);
        Assert.Equal(BackupVerifier.TryReadManifest(olderBackup.FilePath)?.CreatedUtc, listings[2].CreatedUtc);
    }

    [Fact]
    public void AnArchiveIsOpenedOnceAndForgottenWhenItIsGone()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupCatalog catalog = new();
        BackupDescriptor firstBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.HotSave, null, CancellationToken.None);
        BackupListing firstListing = Assert.Single(catalog.List(workspace.Repository, TimeZoneInfo.Local));

        BackupDescriptor secondBackup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Scheduled, SaveCompleteness.HotSave, null, CancellationToken.None);
        List<BackupListing> listingsWithBoth = catalog.List(workspace.Repository, TimeZoneInfo.Local);

        Assert.Equal([secondBackup, firstBackup], listingsWithBoth.ConvertAll(static listing => listing.Backup));
        Assert.Same(firstListing, listingsWithBoth[1]);

        File.Delete(firstBackup.FilePath);

        Assert.Equal([secondBackup], catalog.List(workspace.Repository, TimeZoneInfo.Local).ConvertAll(static listing => listing.Backup));
    }

    [Fact]
    public void ASaveThatWasDeletedStillHasItsBackupsListed()
    {
        using TestWorkspace workspace = new();
        workspace.WriteSampleSave();
        BackupDescriptor backup = workspace.Repository.CreateBackup(workspace.Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        Directory.Delete(workspace.SaveDirectoryPath, recursive: true);

        Assert.Equal([backup], new BackupCatalog().List(workspace.Repository, TimeZoneInfo.Local).ConvertAll(static listing => listing.Backup));
    }

    [Fact]
    public void WithoutABackupFolderTheListIsEmpty()
    {
        using TestWorkspace workspace = new();

        Assert.Empty(new BackupCatalog().List(workspace.Repository, TimeZoneInfo.Local));
    }

    private static void WriteSmallSave(TestWorkspace workspace, SaveIdentity identity)
    {
        string saveDirectoryPath = workspace.Paths.GetSaveDirectoryPath(identity);

        Directory.CreateDirectory(saveDirectoryPath);
        File.WriteAllBytes(Path.Combine(saveDirectoryPath, "map_t.bin"), [1, 2, 3]);
    }
}
