using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BetterSaves.Capture;

/// <summary>
/// Writes the real sizes into every local header, so a later archive can copy each entry as it is.
/// </summary>
internal sealed class ArchiveWriter : IDisposable
{
    private const uint LOCAL_HEADER_SIGNATURE = 0x04034B50;
    private const uint CENTRAL_HEADER_SIGNATURE = 0x02014B50;
    private const uint END_OF_CENTRAL_DIRECTORY_SIGNATURE = 0x06054B50;
    private const uint ZIP64_END_OF_CENTRAL_DIRECTORY_SIGNATURE = 0x06064B50;
    private const uint ZIP64_LOCATOR_SIGNATURE = 0x07064B50;
    private const ushort ZIP64_EXTRA_TAG = 0x0001;

    private const uint ZIP64_MARKER = uint.MaxValue;
    private const ushort ZIP64_COUNT_MARKER = ushort.MaxValue;

    private const int LOCAL_HEADER_FIXED_BYTES = 30;
    private const int CENTRAL_HEADER_FIXED_BYTES = 46;
    private const int END_OF_CENTRAL_DIRECTORY_BYTES = 22;
    private const int ZIP64_END_OF_CENTRAL_DIRECTORY_BYTES = 56;
    private const int ZIP64_LOCATOR_BYTES = 20;
    private const int EXTRA_FIELD_HEADER_BYTES = 2 * sizeof(ushort);
    private const int LOCAL_ZIP64_EXTRA_BYTES = EXTRA_FIELD_HEADER_BYTES + (2 * sizeof(long));
    private const int MAXIMUM_CENTRAL_ZIP64_EXTRA_BYTES = EXTRA_FIELD_HEADER_BYTES + (3 * sizeof(long));
    private const int CHECKSUM_FIELD_OFFSET = 14;
    private const long ZIP64_RECORD_REMAINING_BYTES = ZIP64_END_OF_CENTRAL_DIRECTORY_BYTES - sizeof(uint) - sizeof(long);

    private const ushort VERSION_STORED = 10;
    private const ushort VERSION_DEFLATED = 20;
    private const ushort VERSION_ZIP64 = 45;
    private const ushort VERSION_MADE_BY = VERSION_ZIP64;
    private const ushort METHOD_STORED = 0;
    private const ushort METHOD_DEFLATED = 8;
    private const ushort UTF8_NAME_FLAG = 0x0800;
    private const uint FILE_ATTRIBUTES = 0;
    private const uint DIRECTORY_ATTRIBUTES = 0x10;
    private const ushort NO_COMMENT_LENGTH = 0;
    private const ushort FIRST_DISK = 0;
    private const uint SINGLE_DISK_COUNT = 1;
    private const ushort NO_INTERNAL_ATTRIBUTES = 0;
    private const int MAXIMUM_NAME_BYTES = ushort.MaxValue;
    private const int INITIAL_NAME_BUFFER_BYTES = 512;
    private const int COPY_CHUNK_BYTES = 1024 * 1024;
    private const int HASH_BYTES = ContentDigest.HASH_SIZE_BYTES;

    private const int DOS_EPOCH_YEAR = 1980;
    private const int DOS_YEAR_SHIFT = 9;
    private const int DOS_MONTH_SHIFT = 5;
    private const int DOS_HOUR_SHIFT = 11;
    private const int DOS_MINUTE_SHIFT = 5;
    private const int DOS_SECONDS_PER_STEP = 2;

    private static readonly DateTime EARLIEST_ARCHIVE_TIME = new(DOS_EPOCH_YEAR, 1, 1, 0, 0, 0, DateTimeKind.Local);
    private static readonly DateTime LATEST_ARCHIVE_TIME = new(2107, 12, 31, 23, 59, 58, DateTimeKind.Local);

    private readonly Stream _output;
    private readonly CompressionLevel _compressionLevel;
    private readonly bool _useZip64Everywhere;
    private readonly MemoryStream _centralDirectory = new();
    private readonly MemoryStream _compressedContent = new();
    private readonly IncrementalHash _packedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private byte[] _nameBuffer = new byte[INITIAL_NAME_BUFFER_BYTES];
    private byte[] _headerBuffer = new byte[INITIAL_NAME_BUFFER_BYTES];
    private byte[]? _copyBuffer;
    private long _entryCount;
    private bool _isFinished;

    /// <summary>
    /// Only tests set <paramref name="useZip64Everywhere"/>, so a small archive can try the zip64 fields.
    /// </summary>
    public ArchiveWriter(Stream output, CompressionLevel compressionLevel, bool useZip64Everywhere = false)
    {
        if (!output.CanSeek || !output.CanWrite)
        {
            throw new ArgumentException("The archive must be written to a stream that allows writing and seeking.", nameof(output));
        }

        _output = output;
        _compressionLevel = compressionLevel;
        _useZip64Everywhere = useZip64Everywhere;
    }

    public IndexedEntry WriteFile(string relativePath, ReadOnlySpan<byte> content, ReadOnlySpan<byte> contentHash, FileStamp listedStamp, long lastWriteUtcTicks, bool isReusable)
    {
        byte[] compressedHash = new byte[HASH_BYTES];
        (long entryOffset, EntryHeader header, int headerLength, uint checksum, long compressedLength) =
            WriteKnownEntry(relativePath, content, lastWriteUtcTicks, compressedHash);

        ArchivedFile file = new()
        {
            RelativePath = relativePath,
            Length = content.Length,
            ListedStamp = listedStamp,
            IsReusable = isReusable,
            ContentHash = contentHash.ToArray(),
            Checksum = checksum,
            CompressedLength = compressedLength,
            CompressedHash = compressedHash,
            Header = header,
            HeaderLength = headerLength
        };

        return new IndexedEntry(file, entryOffset);
    }

    public IndexedEntry WriteFileFromDisk(
        string relativePath,
        string fullPath,
        FileStamp listedStamp,
        long lastWriteUtcTicks,
        bool isReusable,
        long expectedLength,
        ReadOnlySpan<byte> expectedHash)
    {
        EnsureWritable();

        long entryOffset = _output.Position;
        ReadOnlySpan<byte> nameBytes = EncodeName(relativePath);

        // The sizes are known only after packing, so the header reserves the zip64 field for them.
        EntryHeader header = CreateHeader(relativePath, METHOD_DEFLATED, lastWriteUtcTicks, usesZip64: true);
        int headerLength = WriteLocalHeader(nameBytes, header, checksum: 0, compressedLength: 0, length: 0, usesZip64: true);

        _copyBuffer ??= new byte[COPY_CHUNK_BYTES];
        using IncrementalHash contentHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        PackedBytesSink packedSink = new(_output, _packedHash);
        uint checksum = 0;
        long length = 0;

        using (SafeFileHandle fileHandle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan))
        using (DeflateStream deflateStream = new(packedSink, _compressionLevel, leaveOpen: true))
        {
            while (true)
            {
                int readCount = RandomAccess.Read(fileHandle, _copyBuffer, length);

                if (readCount == 0)
                {
                    break;
                }

                ReadOnlySpan<byte> chunk = _copyBuffer.AsSpan(0, readCount);
                checksum = Crc32.Append(checksum, chunk);
                contentHash.AppendData(chunk);
                deflateStream.Write(chunk);
                length += readCount;
            }
        }

        byte[] actualContentHash = new byte[HASH_BYTES];
        contentHash.GetHashAndReset(actualContentHash);
        byte[] compressedHash = new byte[HASH_BYTES];
        _packedHash.GetHashAndReset(compressedHash);

        if (length != expectedLength || !actualContentHash.AsSpan().SequenceEqual(expectedHash))
        {
            throw new CaptureUnstableException($"The large file {relativePath} changed while it was written to the archive.");
        }

        long compressedLength = packedSink.WrittenLength;
        long endPosition = _output.Position;
        Span<byte> patch = stackalloc byte[2 * sizeof(long)];
        LittleEndianWriter patchWriter = new(patch);

        patchWriter.WriteUInt32(checksum);
        _output.Position = entryOffset + CHECKSUM_FIELD_OFFSET;
        _output.Write(patch[..sizeof(uint)]);

        patchWriter = new LittleEndianWriter(patch);
        patchWriter.WriteInt64(length);
        patchWriter.WriteInt64(compressedLength);
        _output.Position = entryOffset + LOCAL_HEADER_FIXED_BYTES + nameBytes.Length + EXTRA_FIELD_HEADER_BYTES;
        _output.Write(patch);
        _output.Position = endPosition;

        AddCentralRecord(nameBytes, header, checksum, compressedLength, length, entryOffset, FILE_ATTRIBUTES);

        ArchivedFile file = new()
        {
            RelativePath = relativePath,
            Length = length,
            ListedStamp = listedStamp,
            IsReusable = isReusable,
            ContentHash = actualContentHash,
            Checksum = checksum,
            CompressedLength = compressedLength,
            CompressedHash = compressedHash,
            Header = header,
            HeaderLength = headerLength
        };

        return new IndexedEntry(file, entryOffset);
    }

    public IndexedEntry CopyFile(Stream source, IndexedEntry sourceEntry)
    {
        EnsureWritable();

        ArchivedFile file = sourceEntry.File;
        long entryOffset = _output.Position;
        ReadOnlySpan<byte> nameBytes = EncodeName(file.RelativePath);

        if (_headerBuffer.Length < file.HeaderLength)
        {
            _headerBuffer = new byte[file.HeaderLength];
        }

        Span<byte> localHeader = _headerBuffer.AsSpan(0, file.HeaderLength);
        ReadSource(source, sourceEntry.EntryOffset, localHeader, file);
        CheckLocalHeader(localHeader, nameBytes, file);
        _output.Write(localHeader);

        _copyBuffer ??= new byte[COPY_CHUNK_BYTES];
        long remainingLength = file.CompressedLength;

        while (remainingLength > 0)
        {
            Span<byte> chunk = _copyBuffer.AsSpan(0, (int)Math.Min(remainingLength, _copyBuffer.Length));
            ReadSource(source, sourceOffset: null, chunk, file);
            _packedHash.AppendData(chunk);
            _output.Write(chunk);
            remainingLength -= chunk.Length;
        }

        Span<byte> actualHash = stackalloc byte[HASH_BYTES];
        _packedHash.GetHashAndReset(actualHash);

        if (!actualHash.SequenceEqual(file.CompressedHash))
        {
            throw new ReuseSourceException($"The packed bytes of {file.RelativePath} in the earlier backup are not the ones its index describes.");
        }

        AddCentralRecord(nameBytes, file.Header, file.Checksum, file.CompressedLength, file.Length, entryOffset, FILE_ATTRIBUTES);
        return new IndexedEntry(file, entryOffset);
    }

    public void WriteDirectory(string relativePath, long lastWriteUtcTicks)
    {
        EnsureWritable();

        long entryOffset = _output.Position;
        ReadOnlySpan<byte> nameBytes = EncodeName(relativePath);
        EntryHeader header = CreateHeader(relativePath, METHOD_STORED, lastWriteUtcTicks, _useZip64Everywhere);

        WriteLocalHeader(nameBytes, header, checksum: 0, compressedLength: 0, length: 0, _useZip64Everywhere);
        AddCentralRecord(nameBytes, header, checksum: 0, compressedLength: 0, length: 0, entryOffset, DIRECTORY_ATTRIBUTES);
    }

    public void WriteMetadata(string entryName, ReadOnlySpan<byte> content, long lastWriteUtcTicks)
    {
        Span<byte> unusedHash = stackalloc byte[HASH_BYTES];
        WriteKnownEntry(entryName, content, lastWriteUtcTicks, unusedHash);
    }

    public void Finish()
    {
        EnsureWritable();

        long centralDirectoryOffset = _output.Position;
        long centralDirectoryLength = _centralDirectory.Length;
        _output.Write(_centralDirectory.GetBuffer(), 0, (int)centralDirectoryLength);

        bool countNeedsZip64 = _useZip64Everywhere || _entryCount >= ZIP64_COUNT_MARKER;
        bool lengthNeedsZip64 = _useZip64Everywhere || centralDirectoryLength >= ZIP64_MARKER;
        bool offsetNeedsZip64 = _useZip64Everywhere || centralDirectoryOffset >= ZIP64_MARKER;

        if (countNeedsZip64 || lengthNeedsZip64 || offsetNeedsZip64)
        {
            long zip64RecordOffset = _output.Position;
            Span<byte> zip64Records = stackalloc byte[ZIP64_END_OF_CENTRAL_DIRECTORY_BYTES + ZIP64_LOCATOR_BYTES];
            LittleEndianWriter zip64Writer = new(zip64Records);

            zip64Writer.WriteUInt32(ZIP64_END_OF_CENTRAL_DIRECTORY_SIGNATURE);
            zip64Writer.WriteInt64(ZIP64_RECORD_REMAINING_BYTES);
            zip64Writer.WriteUInt16(VERSION_MADE_BY);
            zip64Writer.WriteUInt16(VERSION_ZIP64);
            zip64Writer.WriteUInt32(FIRST_DISK);
            zip64Writer.WriteUInt32(FIRST_DISK);
            zip64Writer.WriteInt64(_entryCount);
            zip64Writer.WriteInt64(_entryCount);
            zip64Writer.WriteInt64(centralDirectoryLength);
            zip64Writer.WriteInt64(centralDirectoryOffset);

            zip64Writer.WriteUInt32(ZIP64_LOCATOR_SIGNATURE);
            zip64Writer.WriteUInt32(FIRST_DISK);
            zip64Writer.WriteInt64(zip64RecordOffset);
            zip64Writer.WriteUInt32(SINGLE_DISK_COUNT);

            _output.Write(zip64Records);
        }

        Span<byte> endRecord = stackalloc byte[END_OF_CENTRAL_DIRECTORY_BYTES];
        LittleEndianWriter endWriter = new(endRecord);
        ushort entryCountField = countNeedsZip64 ? ZIP64_COUNT_MARKER : (ushort)_entryCount;

        endWriter.WriteUInt32(END_OF_CENTRAL_DIRECTORY_SIGNATURE);
        endWriter.WriteUInt16(FIRST_DISK);
        endWriter.WriteUInt16(FIRST_DISK);
        endWriter.WriteUInt16(entryCountField);
        endWriter.WriteUInt16(entryCountField);
        endWriter.WriteUInt32(lengthNeedsZip64 ? ZIP64_MARKER : (uint)centralDirectoryLength);
        endWriter.WriteUInt32(offsetNeedsZip64 ? ZIP64_MARKER : (uint)centralDirectoryOffset);
        endWriter.WriteUInt16(NO_COMMENT_LENGTH);
        _output.Write(endRecord);

        _isFinished = true;
    }

    public void Dispose()
    {
        _packedHash.Dispose();
        _centralDirectory.Dispose();
        _compressedContent.Dispose();
    }

    internal static (ushort Time, ushort Date) ToDosDateTime(long utcTicks)
    {
        DateTime localTime = utcTicks <= 0 || utcTicks > DateTime.MaxValue.Ticks
            ? EARLIEST_ARCHIVE_TIME
            : new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime();

        if (localTime < EARLIEST_ARCHIVE_TIME)
        {
            localTime = EARLIEST_ARCHIVE_TIME;
        }
        else if (localTime > LATEST_ARCHIVE_TIME)
        {
            localTime = LATEST_ARCHIVE_TIME;
        }

        ushort time = (ushort)((localTime.Hour << DOS_HOUR_SHIFT) | (localTime.Minute << DOS_MINUTE_SHIFT) | (localTime.Second / DOS_SECONDS_PER_STEP));
        ushort date = (ushort)(((localTime.Year - DOS_EPOCH_YEAR) << DOS_YEAR_SHIFT) | (localTime.Month << DOS_MONTH_SHIFT) | localTime.Day);
        return (time, date);
    }

    private (long EntryOffset, EntryHeader Header, int HeaderLength, uint Checksum, long CompressedLength) WriteKnownEntry(
        string name,
        ReadOnlySpan<byte> content,
        long lastWriteUtcTicks,
        Span<byte> compressedHash)
    {
        EnsureWritable();

        long entryOffset = _output.Position;
        ushort method = content.IsEmpty ? METHOD_STORED : METHOD_DEFLATED;
        ReadOnlySpan<byte> packedBytes = method == METHOD_DEFLATED ? Compress(content) : [];
        uint checksum = Crc32.Compute(content);
        ReadOnlySpan<byte> nameBytes = EncodeName(name);
        EntryHeader header = CreateHeader(name, method, lastWriteUtcTicks, _useZip64Everywhere);

        SHA256.HashData(packedBytes, compressedHash);
        int headerLength = WriteLocalHeader(nameBytes, header, checksum, packedBytes.Length, content.Length, _useZip64Everywhere);
        _output.Write(packedBytes);
        AddCentralRecord(nameBytes, header, checksum, packedBytes.Length, content.Length, entryOffset, FILE_ATTRIBUTES);

        return (entryOffset, header, headerLength, checksum, packedBytes.Length);
    }

    private ReadOnlySpan<byte> Compress(ReadOnlySpan<byte> content)
    {
        _compressedContent.SetLength(0);

        using (DeflateStream deflateStream = new(_compressedContent, _compressionLevel, leaveOpen: true))
        {
            deflateStream.Write(content);
        }

        return _compressedContent.GetBuffer().AsSpan(0, (int)_compressedContent.Length);
    }

    private static EntryHeader CreateHeader(string name, ushort method, long lastWriteUtcTicks, bool usesZip64)
    {
        (ushort dosTime, ushort dosDate) = ToDosDateTime(lastWriteUtcTicks);
        ushort versionNeeded = usesZip64 ? VERSION_ZIP64 : method == METHOD_DEFLATED ? VERSION_DEFLATED : VERSION_STORED;
        ushort flags = Ascii.IsValid(name) ? (ushort)0 : UTF8_NAME_FLAG;

        return new EntryHeader(versionNeeded, flags, method, dosTime, dosDate);
    }

    private int WriteLocalHeader(ReadOnlySpan<byte> nameBytes, EntryHeader header, uint checksum, long compressedLength, long length, bool usesZip64)
    {
        int extraLength = usesZip64 ? LOCAL_ZIP64_EXTRA_BYTES : 0;
        Span<byte> fixedPart = stackalloc byte[LOCAL_HEADER_FIXED_BYTES + LOCAL_ZIP64_EXTRA_BYTES];
        LittleEndianWriter writer = new(fixedPart);

        writer.WriteUInt32(LOCAL_HEADER_SIGNATURE);
        writer.WriteUInt16(header.VersionNeeded);
        writer.WriteUInt16(header.Flags);
        writer.WriteUInt16(header.Method);
        writer.WriteUInt16(header.DosTime);
        writer.WriteUInt16(header.DosDate);
        writer.WriteUInt32(checksum);
        writer.WriteUInt32(usesZip64 ? ZIP64_MARKER : (uint)compressedLength);
        writer.WriteUInt32(usesZip64 ? ZIP64_MARKER : (uint)length);
        writer.WriteUInt16((ushort)nameBytes.Length);
        writer.WriteUInt16((ushort)extraLength);
        _output.Write(fixedPart[..LOCAL_HEADER_FIXED_BYTES]);
        _output.Write(nameBytes);

        if (usesZip64)
        {
            LittleEndianWriter extraWriter = new(fixedPart);
            extraWriter.WriteUInt16(ZIP64_EXTRA_TAG);
            extraWriter.WriteUInt16(2 * sizeof(long));
            extraWriter.WriteInt64(length);
            extraWriter.WriteInt64(compressedLength);
            _output.Write(fixedPart[..LOCAL_ZIP64_EXTRA_BYTES]);
        }

        return LOCAL_HEADER_FIXED_BYTES + nameBytes.Length + extraLength;
    }

    private void AddCentralRecord(ReadOnlySpan<byte> nameBytes, EntryHeader header, uint checksum, long compressedLength, long length, long entryOffset, uint externalAttributes)
    {
        bool lengthInZip64 = _useZip64Everywhere || length >= ZIP64_MARKER;
        bool compressedLengthInZip64 = _useZip64Everywhere || compressedLength >= ZIP64_MARKER;
        bool offsetInZip64 = _useZip64Everywhere || entryOffset >= ZIP64_MARKER;
        int zip64DataLength = (lengthInZip64 ? sizeof(long) : 0) + (compressedLengthInZip64 ? sizeof(long) : 0) + (offsetInZip64 ? sizeof(long) : 0);
        int extraLength = zip64DataLength == 0 ? 0 : EXTRA_FIELD_HEADER_BYTES + zip64DataLength;
        ushort versionNeeded = extraLength == 0 ? header.VersionNeeded : Math.Max(header.VersionNeeded, VERSION_ZIP64);

        Span<byte> record = stackalloc byte[Math.Max(CENTRAL_HEADER_FIXED_BYTES, MAXIMUM_CENTRAL_ZIP64_EXTRA_BYTES)];
        LittleEndianWriter writer = new(record);

        writer.WriteUInt32(CENTRAL_HEADER_SIGNATURE);
        writer.WriteUInt16(VERSION_MADE_BY);
        writer.WriteUInt16(versionNeeded);
        writer.WriteUInt16(header.Flags);
        writer.WriteUInt16(header.Method);
        writer.WriteUInt16(header.DosTime);
        writer.WriteUInt16(header.DosDate);
        writer.WriteUInt32(checksum);
        writer.WriteUInt32(compressedLengthInZip64 ? ZIP64_MARKER : (uint)compressedLength);
        writer.WriteUInt32(lengthInZip64 ? ZIP64_MARKER : (uint)length);
        writer.WriteUInt16((ushort)nameBytes.Length);
        writer.WriteUInt16((ushort)extraLength);
        writer.WriteUInt16(NO_COMMENT_LENGTH);
        writer.WriteUInt16(FIRST_DISK);
        writer.WriteUInt16(NO_INTERNAL_ATTRIBUTES);
        writer.WriteUInt32(externalAttributes);
        writer.WriteUInt32(offsetInZip64 ? ZIP64_MARKER : (uint)entryOffset);
        _centralDirectory.Write(record[..CENTRAL_HEADER_FIXED_BYTES]);
        _centralDirectory.Write(nameBytes);

        if (extraLength > 0)
        {
            // The zip64 field holds only the values that did not fit, in this order.
            LittleEndianWriter extraWriter = new(record);
            extraWriter.WriteUInt16(ZIP64_EXTRA_TAG);
            extraWriter.WriteUInt16((ushort)zip64DataLength);

            if (lengthInZip64)
            {
                extraWriter.WriteInt64(length);
            }

            if (compressedLengthInZip64)
            {
                extraWriter.WriteInt64(compressedLength);
            }

            if (offsetInZip64)
            {
                extraWriter.WriteInt64(entryOffset);
            }

            _centralDirectory.Write(record[..extraLength]);
        }

        _entryCount++;
    }

    private static void ReadSource(Stream source, long? sourceOffset, Span<byte> destination, ArchivedFile file)
    {
        try
        {
            if (sourceOffset is long offset && source.Position != offset)
            {
                source.Position = offset;
            }

            source.ReadExactly(destination);
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException or ArgumentOutOfRangeException)
        {
            throw new ReuseSourceException($"The earlier backup could not be read at {file.RelativePath}: {exception.Message}", exception);
        }
    }

    private static void CheckLocalHeader(ReadOnlySpan<byte> localHeader, ReadOnlySpan<byte> nameBytes, ArchivedFile file)
    {
        bool isSameEntry;

        try
        {
            isSameEntry = IsLocalHeaderOf(localHeader, nameBytes, file);
        }
        catch (InvalidDataException)
        {
            isSameEntry = false;
        }

        if (!isSameEntry)
        {
            throw new ReuseSourceException($"The earlier backup does not hold {file.RelativePath} where its index says.");
        }
    }

    private static bool IsLocalHeaderOf(ReadOnlySpan<byte> localHeader, ReadOnlySpan<byte> nameBytes, ArchivedFile file)
    {
        LittleEndianReader reader = new(localHeader);
        uint signature = reader.ReadUInt32();
        EntryHeader header = new(reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
        uint checksum = reader.ReadUInt32();
        uint compressedLengthField = reader.ReadUInt32();
        uint lengthField = reader.ReadUInt32();
        int nameLength = reader.ReadUInt16();
        int extraLength = reader.ReadUInt16();

        bool isSameEntry = signature == LOCAL_HEADER_SIGNATURE
            && header == file.Header
            && checksum == file.Checksum
            && LOCAL_HEADER_FIXED_BYTES + nameLength + extraLength == localHeader.Length
            && reader.ReadBytes(nameLength).SequenceEqual(nameBytes);

        if (isSameEntry)
        {
            long compressedLength = compressedLengthField;
            long length = lengthField;

            if (compressedLengthField == ZIP64_MARKER || lengthField == ZIP64_MARKER)
            {
                (length, compressedLength) = ReadLocalZip64Sizes(reader.ReadBytes(extraLength), lengthField, compressedLengthField);
            }

            isSameEntry = compressedLength == file.CompressedLength && length == file.Length;
        }

        return isSameEntry;
    }

    private static (long Length, long CompressedLength) ReadLocalZip64Sizes(ReadOnlySpan<byte> extraField, uint lengthField, uint compressedLengthField)
    {
        LittleEndianReader reader = new(extraField);

        while (reader.RemainingLength >= EXTRA_FIELD_HEADER_BYTES)
        {
            ushort tag = reader.ReadUInt16();
            ushort dataLength = reader.ReadUInt16();
            ReadOnlySpan<byte> data = reader.ReadBytes(dataLength);

            if (tag == ZIP64_EXTRA_TAG)
            {
                LittleEndianReader dataReader = new(data);
                long length = lengthField == ZIP64_MARKER ? dataReader.ReadInt64() : lengthField;
                long compressedLength = compressedLengthField == ZIP64_MARKER ? dataReader.ReadInt64() : compressedLengthField;
                return (length, compressedLength);
            }
        }

        throw new InvalidDataException("A local header points to a zip64 field it does not have.");
    }

    private ReadOnlySpan<byte> EncodeName(string name)
    {
        int maximumByteCount = Encoding.UTF8.GetMaxByteCount(name.Length);

        if (_nameBuffer.Length < maximumByteCount)
        {
            _nameBuffer = new byte[maximumByteCount];
        }

        int byteCount = Encoding.UTF8.GetBytes(name, _nameBuffer);

        if (byteCount is 0 or > MAXIMUM_NAME_BYTES)
        {
            throw new ArgumentException($"An entry name must have 1 to {MAXIMUM_NAME_BYTES} bytes: {name}", nameof(name));
        }

        return _nameBuffer.AsSpan(0, byteCount);
    }

    private void EnsureWritable()
    {
        if (_isFinished)
        {
            throw new InvalidOperationException("The archive is finished; nothing can be added to it.");
        }
    }

    private sealed class PackedBytesSink(Stream archiveStream, IncrementalHash packedHash) : Stream
    {
        public long WrittenLength { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            packedHash.AppendData(buffer);
            archiveStream.Write(buffer);
            WrittenLength += buffer.Length;
        }

        public override void Flush() => archiveStream.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>
/// The archive being written must be thrown away, and the backup made again without the earlier one.
/// </summary>
internal sealed class ReuseSourceException : IOException
{
    public ReuseSourceException(string message)
        : base(message)
    {
    }

    public ReuseSourceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
