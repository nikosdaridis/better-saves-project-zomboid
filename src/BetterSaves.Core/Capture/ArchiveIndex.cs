using System.IO.Compression;
using System.Text;

namespace BetterSaves.Capture;

internal readonly record struct EntryHeader(ushort VersionNeeded, ushort Flags, ushort Method, ushort DosTime, ushort DosDate);

internal sealed record ArchivedFile
{
    public required string RelativePath { get; init; }

    public required long Length { get; init; }

    public required FileStamp ListedStamp { get; init; }

    public required bool IsReusable { get; init; }

    public required byte[] ContentHash { get; init; }

    public required uint Checksum { get; init; }

    public required long CompressedLength { get; init; }

    public required byte[] CompressedHash { get; init; }

    public required EntryHeader Header { get; init; }

    /// <summary>
    /// The whole local header, with its name and extra field.
    /// </summary>
    public required int HeaderLength { get; init; }

    public bool StandsFor(string relativePath, FileStamp listedStamp) =>
        IsReusable
        && ListedStamp == listedStamp
        && Length == listedStamp.Length
        && string.Equals(RelativePath, relativePath, StringComparison.Ordinal);
}

internal readonly record struct IndexedEntry(ArchivedFile File, long EntryOffset);

internal sealed class ArchiveIndex(List<IndexedEntry> entries)
{
    public const string ARCHIVE_ENTRY_NAME = ".better-saves/index.bin";

    // "BSIX" read as a little endian number.
    private const uint FORMAT_MAGIC = 0x58495342;
    private const int FORMAT_VERSION = 1;
    private const int HASH_BYTES = ContentDigest.HASH_SIZE_BYTES;
    private const int PREAMBLE_BYTES = sizeof(uint) + sizeof(int) + sizeof(int);
    private const int HEADER_FIELD_COUNT = 5;
    private const int RECORD_FIXED_BYTES = (6 * sizeof(long)) + sizeof(uint) + sizeof(int) + (HEADER_FIELD_COUNT * sizeof(ushort)) + sizeof(byte) + (2 * HASH_BYTES);
    private const int MINIMUM_LOCAL_HEADER_BYTES = 30;
    private const int MAXIMUM_LOCAL_HEADER_BYTES = MINIMUM_LOCAL_HEADER_BYTES + (2 * ushort.MaxValue);
    private const byte REUSABLE_FLAG = 1;

    public List<IndexedEntry> Entries { get; } = entries;

    public byte[] ToBytes()
    {
        long totalLength = PREAMBLE_BYTES;

        foreach (IndexedEntry entry in Entries)
        {
            totalLength += sizeof(ushort) + Encoding.UTF8.GetByteCount(entry.File.RelativePath) + RECORD_FIXED_BYTES;
        }

        byte[] bytes = new byte[checked((int)totalLength)];
        LittleEndianWriter writer = new(bytes);
        writer.WriteUInt32(FORMAT_MAGIC);
        writer.WriteInt32(FORMAT_VERSION);
        writer.WriteInt32(Entries.Count);

        foreach (IndexedEntry entry in Entries)
        {
            ArchivedFile file = entry.File;

            writer.WriteUInt16(checked((ushort)Encoding.UTF8.GetByteCount(file.RelativePath)));
            writer.WriteUtf8(file.RelativePath);
            writer.WriteInt64(file.Length);
            writer.WriteInt64(file.ListedStamp.Length);
            writer.WriteInt64(file.ListedStamp.LastWriteUtcTicks);
            writer.WriteInt64(file.ListedStamp.CreationUtcTicks);
            writer.WriteInt64(file.CompressedLength);
            writer.WriteInt64(entry.EntryOffset);
            writer.WriteUInt32(file.Checksum);
            writer.WriteInt32(file.HeaderLength);
            writer.WriteUInt16(file.Header.VersionNeeded);
            writer.WriteUInt16(file.Header.Flags);
            writer.WriteUInt16(file.Header.Method);
            writer.WriteUInt16(file.Header.DosTime);
            writer.WriteUInt16(file.Header.DosDate);
            writer.WriteByte(file.IsReusable ? REUSABLE_FLAG : (byte)0);
            writer.WriteBytes(file.ContentHash);
            writer.WriteBytes(file.CompressedHash);
        }

        return bytes;
    }

    public static ArchiveIndex Read(ZipArchiveEntry indexEntry)
    {
        if (indexEntry.Length > Array.MaxLength)
        {
            throw new InvalidDataException("The backup's index is larger than it can ever be.");
        }

        byte[] indexBytes = new byte[indexEntry.Length];

        using (Stream indexStream = indexEntry.Open())
        {
            indexStream.ReadExactly(indexBytes);
        }

        return Parse(indexBytes);
    }

    public static ArchiveIndex Parse(ReadOnlySpan<byte> data)
    {
        LittleEndianReader reader = new(data);

        if (reader.ReadUInt32() != FORMAT_MAGIC)
        {
            throw new InvalidDataException("The backup's index does not start the way an index does.");
        }

        int formatVersion = reader.ReadInt32();

        if (formatVersion != FORMAT_VERSION)
        {
            throw new InvalidDataException($"The backup's index has layout {formatVersion}, which this version cannot read.");
        }

        int entryCount = reader.ReadInt32();

        if (entryCount < 0 || entryCount > reader.RemainingLength / RECORD_FIXED_BYTES)
        {
            throw new InvalidDataException($"The backup's index claims {entryCount} files, more than its {data.Length} bytes can hold.");
        }

        List<IndexedEntry> entries = new(entryCount);

        for (int entryIndex = 0; entryIndex < entryCount; entryIndex++)
        {
            int pathByteCount = reader.ReadUInt16();
            string relativePath = Encoding.UTF8.GetString(reader.ReadBytes(pathByteCount));
            long length = reader.ReadInt64();
            FileStamp listedStamp = new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
            long compressedLength = reader.ReadInt64();
            long entryOffset = reader.ReadInt64();
            uint checksum = reader.ReadUInt32();
            int headerLength = reader.ReadInt32();
            EntryHeader header = new(reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
            bool isReusable = reader.ReadByte() == REUSABLE_FLAG;
            byte[] contentHash = reader.ReadBytes(HASH_BYTES).ToArray();
            byte[] compressedHash = reader.ReadBytes(HASH_BYTES).ToArray();

            if (pathByteCount == 0
                || length < 0
                || compressedLength < 0
                || entryOffset < 0
                || headerLength < MINIMUM_LOCAL_HEADER_BYTES + pathByteCount
                || headerLength > MAXIMUM_LOCAL_HEADER_BYTES)
            {
                throw new InvalidDataException($"The backup's index has an impossible record for {relativePath}.");
            }

            entries.Add(new IndexedEntry(
                new ArchivedFile
                {
                    RelativePath = relativePath,
                    Length = length,
                    ListedStamp = listedStamp,
                    IsReusable = isReusable,
                    ContentHash = contentHash,
                    Checksum = checksum,
                    CompressedLength = compressedLength,
                    CompressedHash = compressedHash,
                    Header = header,
                    HeaderLength = headerLength
                },
                entryOffset));
        }

        if (reader.RemainingLength != 0)
        {
            throw new InvalidDataException($"The backup's index has {reader.RemainingLength} bytes after its last record.");
        }

        return new ArchiveIndex(entries);
    }

    public Dictionary<string, IndexedEntry> CreatePathMap()
    {
        Dictionary<string, IndexedEntry> entryMap = new(Entries.Count, StringComparer.OrdinalIgnoreCase);

        foreach (IndexedEntry entry in Entries)
        {
            entryMap[entry.File.RelativePath] = entry;
        }

        return entryMap;
    }
}
