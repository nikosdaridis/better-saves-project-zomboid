using System.IO.Compression;

namespace BetterSaves.Capture;

public sealed record SaveCaptureSettings
{
    /// <summary>
    /// A writer pausing inside a file for longer than this would go unnoticed.
    /// </summary>
    public TimeSpan MinimumPassGap { get; init; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(150);

    public int MaximumSettleRounds { get; init; } = 60;

    /// <summary>
    /// Larger files are streamed into the archive instead of held in memory.
    /// </summary>
    public long LargeFileThresholdBytes { get; init; } = 64L * 1024 * 1024;

    public CompressionLevel CompressionLevel { get; init; } = CompressionLevel.Fastest;

    /// <summary>
    /// A file read within this time of its last write is read again next time, as a second write could keep its stamp.
    /// </summary>
    public TimeSpan QuietWriteAge { get; init; } = TimeSpan.FromSeconds(4);
}

internal sealed record CaptureResult
{
    public required int FileCount { get; init; }

    /// <summary>
    /// The size of the files before compression.
    /// </summary>
    public required long TotalBytes { get; init; }

    public required int ReadFileCount { get; init; }

    public required int ReusedFileCount { get; init; }

    /// <summary>
    /// Counted by unit, so a database and its companion files count once.
    /// </summary>
    public required int ChangedDuringCaptureCount { get; init; }

    public required int SettleRoundCount { get; init; }

    public required string ContentDigest { get; init; }

    public required ArchiveIndex Index { get; init; }

    /// <summary>
    /// One flag per entry of the index, set where the file was packed anew.
    /// </summary>
    public required IReadOnlyList<bool> FreshEntryFlags { get; init; }

    public required TimeSpan Duration { get; init; }
}

/// <summary>
/// The archive being written must be thrown away, and the capture tried again later.
/// </summary>
public sealed class CaptureUnstableException : IOException
{
    public CaptureUnstableException(string message)
        : base(message)
    {
    }
}
