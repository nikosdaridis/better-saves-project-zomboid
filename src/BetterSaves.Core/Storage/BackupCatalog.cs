using BetterSaves.Domain;

namespace BetterSaves.Storage;

public sealed record BackupListing
{
    public required BackupDescriptor Backup { get; init; }

    /// <summary>
    /// When the copy started.
    /// </summary>
    public required DateTimeOffset CreatedUtc { get; init; }

    public GameSnapshotInfo? Game { get; init; }

    public SavePicture? Picture { get; init; }

    /// <summary>
    /// The name of the picture's copy that the mod can load, or <see langword="null"/> until there is one.
    /// </summary>
    public string? PictureFileName { get; init; }

    /// <summary>
    /// Set only on the newest backup of a save that is gone.
    /// </summary>
    public SaveAbsence? Absence { get; init; }
}

public sealed record SavePicture(DateTimeOffset WrittenUtc, long LengthBytes);

/// <summary>
/// Without <paramref name="BackupsDeletedUtc"/> the backups stay.
/// </summary>
public sealed record SaveAbsence(bool WasDeletedInGame, DateTimeOffset? BackupsDeletedUtc);

internal sealed record ArchiveSummary(BackupManifest? Manifest, SavePicture? Picture);

/// <summary>
/// It remembers what it read from each archive, so one instance must not be used by two threads at once.
/// </summary>
public sealed class BackupCatalog
{
    private Dictionary<string, BackupListing> _listingByFilePathMap = new(StringComparer.OrdinalIgnoreCase);

    public List<BackupListing> List(BackupRepository repository, TimeZoneInfo localTimeZone)
    {
        List<BackupDescriptor> backups = repository.ListAllBackups();
        List<BackupListing> listings = new(backups.Count);

        // Built anew on every listing, so an archive that is gone is forgotten.
        Dictionary<string, BackupListing> currentListingByFilePathMap = new(backups.Count, StringComparer.OrdinalIgnoreCase);

        foreach (BackupDescriptor backup in backups)
        {
            // A finished archive never changes, so its path and size are enough to know it again.
            if (!_listingByFilePathMap.TryGetValue(backup.FilePath, out BackupListing? listing) || listing.Backup.SizeBytes != backup.SizeBytes)
            {
                ArchiveSummary summary = BackupVerifier.ReadSummary(backup.FilePath);

                listing = new BackupListing
                {
                    Backup = backup,
                    CreatedUtc = summary.Manifest?.CreatedUtc ?? ToUtc(backup.CreatedLocal, localTimeZone),
                    Game = summary.Manifest?.Game,
                    Picture = summary.Picture
                };
            }

            currentListingByFilePathMap[backup.FilePath] = listing;
            listings.Add(listing);
        }

        _listingByFilePathMap = currentListingByFilePathMap;
        return listings;
    }

    private static DateTimeOffset ToUtc(DateTime localTime, TimeZoneInfo localTimeZone)
    {
        // The time comes from a file name, so it carries no zone of its own.
        DateTime unspecifiedLocalTime = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);

        return new DateTimeOffset(unspecifiedLocalTime, localTimeZone.GetUtcOffset(unspecifiedLocalTime)).ToUniversalTime();
    }
}
