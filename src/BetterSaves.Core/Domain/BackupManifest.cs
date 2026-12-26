namespace BetterSaves.Domain;

public sealed record BackupManifest
{
    public const int CURRENT_FORMAT_VERSION = 1;

    public const string ARCHIVE_ENTRY_NAME = ".better-saves/manifest.json";

    public const string ARCHIVE_METADATA_DIRECTORY_NAME = ".better-saves";

    public const string ARCHIVE_METADATA_PREFIX = ARCHIVE_METADATA_DIRECTORY_NAME + "/";

    public required int FormatVersion { get; init; }

    public required string ToolVersion { get; init; }

    public required string GameMode { get; init; }

    public required string SaveName { get; init; }

    public required BackupKind Kind { get; init; }

    public required SaveCompleteness Completeness { get; init; }

    /// <summary>
    /// When the copy started.
    /// </summary>
    public required DateTimeOffset CreatedUtc { get; init; }

    public required long CaptureDurationMilliseconds { get; init; }

    public required int FileCount { get; init; }

    /// <summary>
    /// The size of the files before compression.
    /// </summary>
    public required long TotalBytes { get; init; }

    public int? ReusedFileCount { get; init; }

    public required int ChangedDuringCaptureCount { get; init; }

    public required string ContentDigest { get; init; }

    public GameSnapshotInfo? Game { get; init; }
}

public sealed record GameSnapshotInfo
{
    public string? GameVersion { get; init; }

    public string? GameDateText { get; init; }

    public string? CharacterName { get; init; }

    /// <summary>
    /// Counted in game time, not real time.
    /// </summary>
    public double? HoursSurvived { get; init; }

    public long? FullSaveDurationMilliseconds { get; init; }

    public PlayerState? PlayerState { get; init; }
}
