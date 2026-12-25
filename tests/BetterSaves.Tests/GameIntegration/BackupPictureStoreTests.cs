using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;
using BetterSaves.Tests.Watching;

namespace BetterSaves.Tests.GameIntegration;

public sealed class BackupPictureStoreTests : IDisposable
{
    private const string SAVE_PICTURE_FILE_NAME = "thumb.png";
    private const string FOREIGN_FILE_NAME = "notes.png";
    private const string PICTURE_NAME_PATTERN = "^better-saves-[0-9a-f]{16}\\.png$";

    private static readonly byte[] FIRST_PICTURE = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
    private static readonly byte[] SECOND_PICTURE = [0x89, 0x50, 0x4E, 0x47, 4, 5, 6, 7];

    // A zip archive keeps a file's time only to two seconds.
    private static readonly TimeSpan ARCHIVE_TIME_TOLERANCE = TimeSpan.FromSeconds(2);
    private static readonly DateTime LONG_AGO_UTC = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TestWorkspace _workspace = new();
    private readonly RecordingLog _log = new();
    private readonly BackupCatalog _catalog = new();
    private readonly BackupPictureStore _store;

    public BackupPictureStoreTests()
    {
        _store = new BackupPictureStore(_workspace.Paths.ModChannelDirectoryPath, _log);
        _workspace.WriteSampleSave();
    }

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void ThePictureABackupHoldsIsReadWithItsTime()
    {
        string picturePath = _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, FIRST_PICTURE);
        DateTime writtenUtc = File.GetLastWriteTimeUtc(picturePath);
        CreateBackup(BackupKind.Scheduled);

        BackupListing listing = Assert.Single(_catalog.List(_workspace.Repository, TimeZoneInfo.Utc));

        Assert.NotNull(listing.Picture);
        Assert.Equal(FIRST_PICTURE.Length, listing.Picture.LengthBytes);
        Assert.InRange(listing.Picture.WrittenUtc.UtcDateTime, writtenUtc - ARCHIVE_TIME_TOLERANCE, writtenUtc + ARCHIVE_TIME_TOLERANCE);
        Assert.Null(listing.PictureFileName);
    }

    [Fact]
    public void ThePictureOfAListedBackupIsPutWhereTheGameCanLoadIt()
    {
        _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, FIRST_PICTURE);
        CreateBackup(BackupKind.Scheduled);

        BackupListing listing = Assert.Single(Synchronize());

        Assert.NotNull(listing.PictureFileName);
        Assert.Matches(PICTURE_NAME_PATTERN, listing.PictureFileName);
        Assert.Equal(FIRST_PICTURE, File.ReadAllBytes(Path.Combine(_store.DirectoryPath, listing.PictureFileName)));

        Assert.Equal([listing.PictureFileName], ListPictureFolder());
        Assert.Equal(string.Empty, _log.ToString());
    }

    [Fact]
    public void ABackupWithoutAPictureIsListedWithoutOne()
    {
        // A save that the game never saved in full has no picture yet.
        File.Delete(Path.Combine(_workspace.SaveDirectoryPath, SAVE_PICTURE_FILE_NAME));
        CreateBackup(BackupKind.Scheduled);

        BackupListing listing = Assert.Single(Synchronize());

        Assert.Null(listing.Picture);
        Assert.Null(listing.PictureFileName);
        Assert.Empty(ListPictureFolder());
    }

    [Fact]
    public void ThePictureOfABackupThatIsGoneIsRemovedAndNothingElse()
    {
        _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, FIRST_PICTURE);
        BackupDescriptor firstBackup = CreateBackup(BackupKind.Scheduled);
        _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, SECOND_PICTURE);
        CreateBackup(BackupKind.Manual);
        List<BackupListing> bothListings = Synchronize();

        Assert.Equal(2, ListPictureFolder().Count);

        // Another program's file, and a picture whose copy was cut off.
        File.WriteAllBytes(Path.Combine(_store.DirectoryPath, FOREIGN_FILE_NAME), [1]);
        File.WriteAllBytes(Path.Combine(_store.DirectoryPath, "better-saves-0000000000000000.png.part"), [1]);
        File.Delete(firstBackup.FilePath);

        BackupListing remainingListing = Assert.Single(Synchronize());

        Assert.Equal([remainingListing.PictureFileName, FOREIGN_FILE_NAME], ListPictureFolder().Order(StringComparer.Ordinal));
        Assert.Contains(bothListings, listing => listing.PictureFileName == remainingListing.PictureFileName);
        Assert.Equal(SECOND_PICTURE, File.ReadAllBytes(Path.Combine(_store.DirectoryPath, remainingListing.PictureFileName!)));
    }

    [Fact]
    public void APictureThatIsInPlaceIsNotCopiedAgain()
    {
        _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, FIRST_PICTURE);
        CreateBackup(BackupKind.Scheduled);
        string pictureFileName = Assert.Single(Synchronize()).PictureFileName ?? string.Empty;
        string picturePath = Path.Combine(_store.DirectoryPath, pictureFileName);
        File.SetLastWriteTimeUtc(picturePath, LONG_AGO_UTC);

        Synchronize();

        Assert.Equal(LONG_AGO_UTC, File.GetLastWriteTimeUtc(picturePath));
    }

    [Fact]
    public void TwoBackupsWithDifferentPicturesNeverShareAName()
    {
        _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, FIRST_PICTURE);
        CreateBackup(BackupKind.Scheduled);
        _workspace.WriteSaveFile(SAVE_PICTURE_FILE_NAME, SECOND_PICTURE);
        CreateBackup(BackupKind.Manual);

        List<BackupListing> listings = Synchronize();

        Assert.Equal(2, listings.Select(static listing => listing.PictureFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    private BackupDescriptor CreateBackup(BackupKind kind) =>
        _workspace.Repository.CreateBackup(_workspace.Identity, kind, SaveCompleteness.Closed, game: null, CancellationToken.None);

    private List<BackupListing> Synchronize() =>
        _store.Synchronize(BackupListMessage.SelectListed(_catalog.List(_workspace.Repository, TimeZoneInfo.Utc)));

    private List<string> ListPictureFolder() =>
        Directory.Exists(_store.DirectoryPath)
            ? [.. Directory.GetFiles(_store.DirectoryPath).Select(static filePath => Path.GetFileName(filePath))]
            : [];
}
