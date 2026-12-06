namespace BetterSaves.Domain;

public sealed record BackupDescriptor
{
    public required string FilePath { get; init; }

    public required SaveIdentity Identity { get; init; }

    /// <summary>
    /// When the copy started.
    /// </summary>
    public required DateTime CreatedLocal { get; init; }

    public required BackupKind Kind { get; init; }

    public required SaveCompleteness Completeness { get; init; }

    public required long SizeBytes { get; init; }

    /// <summary>
    /// Tells apart backups made in the same second.
    /// </summary>
    public DateTime WrittenUtc { get; init; }

    public string FileName => Path.GetFileName(FilePath);
}
