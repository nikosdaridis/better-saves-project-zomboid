using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;
using BetterSaves.Storage;

namespace BetterSaves.GameIntegration;

/// <summary>
/// The game keeps a picture under its path, even one it failed to load, so every picture needs a name of its own.
/// </summary>
internal sealed class BackupPictureStore(string channelDirectoryPath, IBetterSavesLog log)
{
    /// <summary>
    /// BetterSavesClient.lua names this folder too, and the form of the file names in it.
    /// </summary>
    public const string DIRECTORY_NAME = "pictures";

    private const string FILE_NAME_PREFIX = "better-saves-";
    private const string PICTURE_EXTENSION = ".png";
    private const string PARTIAL_EXTENSION = ".part";
    private const string OWN_FILE_PATTERN = FILE_NAME_PREFIX + "*";
    private const int NAME_HASH_HEX_LENGTH = 16;

    private readonly HashSet<string> _reportedBackupPathSet = new(StringComparer.OrdinalIgnoreCase);

    public string DirectoryPath { get; } = Path.Combine(channelDirectoryPath, DIRECTORY_NAME);

    /// <summary>
    /// Also removes the pictures of all other backups, so the listings must be complete.
    /// </summary>
    public List<BackupListing> Synchronize(IEnumerable<BackupListing> listings)
    {
        List<BackupListing> synchronizedListings = [];
        HashSet<string> wantedFileNameSet = new(StringComparer.OrdinalIgnoreCase);

        foreach (BackupListing listing in listings)
        {
            if (listing.Picture is not SavePicture picture)
            {
                synchronizedListings.Add(listing);
                continue;
            }

            string fileName = ToFileName(listing.Backup, picture);
            wantedFileNameSet.Add(fileName);
            synchronizedListings.Add(TryPlacePicture(listing, picture, fileName) ? listing with { PictureFileName = fileName } : listing);
        }

        RemoveAllBut(wantedFileNameSet);
        return synchronizedListings;
    }

    private static string ToFileName(BackupDescriptor backup, SavePicture picture)
    {
        string identityText = string.Create(CultureInfo.InvariantCulture, $"{backup.FilePath}|{picture.WrittenUtc.UtcTicks}|{picture.LengthBytes}");
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(identityText), hash);

        return string.Concat(FILE_NAME_PREFIX, Convert.ToHexStringLower(hash)[..NAME_HASH_HEX_LENGTH], PICTURE_EXTENSION);
    }

    private bool TryPlacePicture(BackupListing listing, SavePicture picture, string fileName)
    {
        string picturePath = Path.Combine(DirectoryPath, fileName);

        try
        {
            FileInfo placedPicture = new(picturePath);

            if (placedPicture.Exists && placedPicture.Length == picture.LengthBytes)
            {
                return true;
            }

            CopyPicture(listing.Backup.FilePath, picturePath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (_reportedBackupPathSet.Add(listing.Backup.FilePath))
            {
                log.Warning($"The picture of {listing.Backup.FileName} could not be put where the game shows it: {exception.Message}");
            }

            return false;
        }
    }

    private void CopyPicture(string backupFilePath, string picturePath)
    {
        Directory.CreateDirectory(DirectoryPath);
        string partialPath = picturePath + PARTIAL_EXTENSION;

        using (FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, BackupVerifier.ARCHIVE_READ_SHARE))
        using (ZipArchive archive = new(archiveFile, ZipArchiveMode.Read))
        {
            ZipArchiveEntry pictureEntry = archive.GetEntry(BackupVerifier.SAVE_PICTURE_ENTRY_NAME)
                ?? throw new InvalidDataException("The backup holds no picture of the game.");

            using Stream pictureStream = pictureEntry.Open();
            using FileStream partialFile = new(partialPath, FileMode.Create, FileAccess.Write, FileShare.None);
            pictureStream.CopyTo(partialFile);
        }

        // The game must never find half a picture under the final name.
        File.Move(partialPath, picturePath, overwrite: true);
    }

    private void RemoveAllBut(HashSet<string> wantedFileNameSet)
    {
        try
        {
            if (!Directory.Exists(DirectoryPath))
            {
                return;
            }

            foreach (string filePath in Directory.EnumerateFiles(DirectoryPath, OWN_FILE_PATTERN))
            {
                if (!wantedFileNameSet.Contains(Path.GetFileName(filePath)))
                {
                    TryDelete(filePath);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next listing cleans up.
        }
    }

    private static void TryDelete(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The game may be reading it, and the next listing removes it.
        }
    }
}
