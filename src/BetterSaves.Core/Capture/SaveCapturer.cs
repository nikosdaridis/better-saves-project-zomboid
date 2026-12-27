using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace BetterSaves.Capture;

/// <summary>
/// One instance keeps its read buffer between captures, so it must not be used by two threads at once.
/// </summary>
internal sealed class SaveCapturer(SaveCaptureSettings settings)
{
    private const int HASH_SIZE_BYTES = ContentDigest.HASH_SIZE_BYTES;
    private const int INITIAL_BUFFER_BYTES = 4 * 1024 * 1024;
    private const int STREAM_CHUNK_BYTES = 1024 * 1024;
    private const int UNIT_CAPACITY = SaveFileCatalog.MAXIMUM_UNIT_FILE_COUNT;
    private const int REPORTED_UNSTABLE_FILE_COUNT = 5;
    private const int NO_ENTRY = -1;
    private const long ABSENT_LENGTH = -1;
    private const long BUSY_LENGTH = -2;

    private byte[] _buffer = new byte[INITIAL_BUFFER_BYTES];
    private byte[]? _streamChunk;

    internal CaptureResult Capture(string saveDirectoryPath, ArchiveWriter writer, ReuseSource? source, CancellationToken cancellationToken)
    {
        long startedTimestamp = Stopwatch.GetTimestamp();

        // File times come from the system clock, so this cutoff must come from it too.
        long quietBeforeUtcTicks = DateTime.UtcNow.Ticks - settings.QuietWriteAge.Ticks;
        SaveFileCatalog catalog = SaveFileCatalog.Build(saveDirectoryPath);
        int fileCount = catalog.Files.Count;

        long[] baselineLengths = ArrayPool<long>.Shared.Rent(Math.Max(fileCount, 1));
        byte[] baselineHashes = ArrayPool<byte>.Shared.Rent(Math.Max(fileCount * HASH_SIZE_BYTES, 1));

        try
        {
            CaptureRun run = new(this, catalog, writer, baselineLengths, baselineHashes, quietBeforeUtcTicks);
            List<int> unitIndexesToRead = run.SelectUnitsToRead(source?.EntryMap);

            run.ReadBaseline(unitIndexesToRead, cancellationToken);
            WaitForPassGap(startedTimestamp, cancellationToken);

            List<int> unsettledUnitIndexes = run.WriteStableUnits(unitIndexesToRead, mayBeReused: true, cancellationToken);
            int changedDuringCaptureCount = unsettledUnitIndexes.Count;
            int settleRoundCount = run.SettleAndWrite(unsettledUnitIndexes, mayBeReused: true, cancellationToken);

            List<int> lateUnitIndexes = run.CompareWithSecondListing(catalog.ListStampsAgain(saveDirectoryPath));

            if (lateUnitIndexes.Count > 0)
            {
                long lateStartedTimestamp = Stopwatch.GetTimestamp();
                changedDuringCaptureCount += lateUnitIndexes.Count;

                run.ReadBaseline(lateUnitIndexes, cancellationToken);
                WaitForPassGap(lateStartedTimestamp, cancellationToken);

                List<int> lateUnsettledUnitIndexes = run.WriteStableUnits(lateUnitIndexes, mayBeReused: false, cancellationToken);
                settleRoundCount += run.SettleAndWrite(lateUnsettledUnitIndexes, mayBeReused: false, cancellationToken);
            }

            if (source is not null)
            {
                run.CopyReusedUnits(source, cancellationToken);
            }

            long directoryTimeUtcTicks = DateTime.UtcNow.Ticks;

            foreach (string emptyDirectoryPath in catalog.EmptyDirectoryPaths)
            {
                writer.WriteDirectory(emptyDirectoryPath, directoryTimeUtcTicks);
            }

            return new CaptureResult
            {
                FileCount = run.WrittenFileCount,
                TotalBytes = run.WrittenByteCount,
                ReadFileCount = run.ReadFileCount,
                ReusedFileCount = run.ReusedFileCount,
                ChangedDuringCaptureCount = changedDuringCaptureCount,
                SettleRoundCount = settleRoundCount,
                ContentDigest = run.ComputeDigest(),
                Index = run.BuildIndex(),
                FreshEntryFlags = run.FreshEntryFlags,
                Duration = Stopwatch.GetElapsedTime(startedTimestamp)
            };
        }
        finally
        {
            ArrayPool<long>.Shared.Return(baselineLengths);
            ArrayPool<byte>.Shared.Return(baselineHashes);
        }
    }

    private void WaitForPassGap(long passStartedTimestamp, CancellationToken cancellationToken)
    {
        TimeSpan passGapLeft = settings.MinimumPassGap - Stopwatch.GetElapsedTime(passStartedTimestamp);

        if (passGapLeft > TimeSpan.Zero)
        {
            cancellationToken.WaitHandle.WaitOne(passGapLeft);
        }
    }

    private sealed class CaptureRun(
        SaveCapturer capturer,
        SaveFileCatalog catalog,
        ArchiveWriter writer,
        long[] baselineLengths,
        byte[] baselineHashes,
        long quietBeforeUtcTicks)
    {
        private readonly IndexedEntry?[] _reuseCandidates = new IndexedEntry?[catalog.Units.Count];
        private readonly int[] _entryIndexByFile = CreateEntryIndexByFile(catalog.Files.Count);
        private readonly List<IndexedEntry> _entries = new(catalog.Files.Count);
        private readonly List<bool> _freshEntryFlags = new(catalog.Files.Count);

        public int WrittenFileCount { get; private set; }

        public long WrittenByteCount { get; private set; }

        public int ReadFileCount { get; private set; }

        public int ReusedFileCount { get; private set; }

        public IReadOnlyList<bool> FreshEntryFlags => _freshEntryFlags;

        public List<int> SelectUnitsToRead(Dictionary<string, IndexedEntry>? sourceEntryMap)
        {
            List<int> unitIndexesToRead = new(catalog.Units.Count);

            for (int unitIndex = 0; unitIndex < catalog.Units.Count; unitIndex++)
            {
                CaptureUnit unit = catalog.Units[unitIndex];
                SaveFileEntry firstFile = catalog.Files[unit.FirstFileIndex];

                // A database unit always has its companions with it, so a unit of one file is never a database.
                if (sourceEntryMap is not null
                    && unit.FileCount == 1
                    && sourceEntryMap.TryGetValue(firstFile.RelativePath, out IndexedEntry sourceEntry)
                    && sourceEntry.File.StandsFor(firstFile.RelativePath, firstFile.Stamp))
                {
                    _reuseCandidates[unitIndex] = sourceEntry;
                    continue;
                }

                unitIndexesToRead.Add(unitIndex);
            }

            return unitIndexesToRead;
        }

        public void ReadBaseline(List<int> unitIndexes, CancellationToken cancellationToken)
        {
            Span<long> lengths = stackalloc long[UNIT_CAPACITY];
            Span<long> lastWriteUtcTicks = stackalloc long[UNIT_CAPACITY];
            Span<int> bufferOffsets = stackalloc int[UNIT_CAPACITY];
            Span<bool> streamedFlags = stackalloc bool[UNIT_CAPACITY];
            Span<byte> hashes = stackalloc byte[UNIT_CAPACITY * HASH_SIZE_BYTES];

            foreach (int unitIndex in unitIndexes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CaptureUnit unit = catalog.Units[unitIndex];
                ReadUnit(unit, lengths, lastWriteUtcTicks, bufferOffsets, streamedFlags, hashes);
                StoreBaseline(unit, lengths, hashes);
            }
        }

        public List<int> WriteStableUnits(List<int> unitIndexes, bool mayBeReused, CancellationToken cancellationToken)
        {
            Span<long> lengths = stackalloc long[UNIT_CAPACITY];
            Span<long> lastWriteUtcTicks = stackalloc long[UNIT_CAPACITY];
            Span<int> bufferOffsets = stackalloc int[UNIT_CAPACITY];
            Span<bool> streamedFlags = stackalloc bool[UNIT_CAPACITY];
            Span<byte> hashes = stackalloc byte[UNIT_CAPACITY * HASH_SIZE_BYTES];
            List<int> unsettledUnitIndexes = [];

            foreach (int unitIndex in unitIndexes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CaptureUnit unit = catalog.Units[unitIndex];
                ReadUnit(unit, lengths, lastWriteUtcTicks, bufferOffsets, streamedFlags, hashes);

                if (MatchesBaseline(unit, lengths, hashes))
                {
                    WriteUnit(unit, lengths, lastWriteUtcTicks, bufferOffsets, streamedFlags, hashes, mayBeReused);
                }
                else
                {
                    StoreBaseline(unit, lengths, hashes);
                    unsettledUnitIndexes.Add(unitIndex);
                }
            }

            return unsettledUnitIndexes;
        }

        public int SettleAndWrite(List<int> unsettledUnitIndexes, bool mayBeReused, CancellationToken cancellationToken)
        {
            Span<long> lengths = stackalloc long[UNIT_CAPACITY];
            Span<long> lastWriteUtcTicks = stackalloc long[UNIT_CAPACITY];
            Span<int> bufferOffsets = stackalloc int[UNIT_CAPACITY];
            Span<bool> streamedFlags = stackalloc bool[UNIT_CAPACITY];
            Span<byte> hashes = stackalloc byte[UNIT_CAPACITY * HASH_SIZE_BYTES];
            int settleRoundCount = 0;

            while (unsettledUnitIndexes.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (settleRoundCount >= capturer.Settings.MaximumSettleRounds)
                {
                    throw new CaptureUnstableException(DescribeUnsettledUnits(unsettledUnitIndexes));
                }

                settleRoundCount++;
                cancellationToken.WaitHandle.WaitOne(capturer.Settings.SettleDelay);

                for (int listIndex = unsettledUnitIndexes.Count - 1; listIndex >= 0; listIndex--)
                {
                    CaptureUnit unit = catalog.Units[unsettledUnitIndexes[listIndex]];
                    ReadUnit(unit, lengths, lastWriteUtcTicks, bufferOffsets, streamedFlags, hashes);

                    if (MatchesBaseline(unit, lengths, hashes))
                    {
                        WriteUnit(unit, lengths, lastWriteUtcTicks, bufferOffsets, streamedFlags, hashes, mayBeReused);

                        // The order of the list does not matter, so the last index takes the freed slot.
                        unsettledUnitIndexes[listIndex] = unsettledUnitIndexes[^1];
                        unsettledUnitIndexes.RemoveAt(unsettledUnitIndexes.Count - 1);
                    }
                    else
                    {
                        StoreBaseline(unit, lengths, hashes);
                    }
                }
            }

            return settleRoundCount;
        }

        public List<int> CompareWithSecondListing(FileStamp[] secondStamps)
        {
            for (int fileIndex = 0; fileIndex < catalog.Files.Count; fileIndex++)
            {
                int entryIndex = _entryIndexByFile[fileIndex];

                if (entryIndex == NO_ENTRY)
                {
                    continue;
                }

                IndexedEntry entry = _entries[entryIndex];

                if (entry.File.IsReusable && secondStamps[fileIndex] != catalog.Files[fileIndex].Stamp)
                {
                    // The content that was read is right, but the stamp no longer proves it, so the next backup reads it again.
                    _entries[entryIndex] = entry with { File = entry.File with { IsReusable = false } };
                }
            }

            List<int> lateUnitIndexes = [];

            for (int unitIndex = 0; unitIndex < _reuseCandidates.Length; unitIndex++)
            {
                if (_reuseCandidates[unitIndex] is null)
                {
                    continue;
                }

                int fileIndex = catalog.Units[unitIndex].FirstFileIndex;

                if (secondStamps[fileIndex] != catalog.Files[fileIndex].Stamp)
                {
                    _reuseCandidates[unitIndex] = null;
                    lateUnitIndexes.Add(unitIndex);
                }
            }

            return lateUnitIndexes;
        }

        public void CopyReusedUnits(ReuseSource source, CancellationToken cancellationToken)
        {
            List<IndexedEntry> reusedEntries = [];

            foreach (IndexedEntry? reuseCandidate in _reuseCandidates)
            {
                if (reuseCandidate is IndexedEntry sourceEntry)
                {
                    reusedEntries.Add(sourceEntry);
                }
            }

            if (reusedEntries.Count == 0)
            {
                return;
            }

            reusedEntries.Sort(static (leftEntry, rightEntry) => leftEntry.EntryOffset.CompareTo(rightEntry.EntryOffset));
            using FileStream sourceStream = source.OpenArchive();

            foreach (IndexedEntry sourceEntry in reusedEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddEntry(writer.CopyFile(sourceStream, sourceEntry), isFresh: false, NO_ENTRY);
                ReusedFileCount++;
            }
        }

        public ArchiveIndex BuildIndex() => new(_entries);

        public string ComputeDigest()
        {
            using ContentDigest digest = new();

            foreach (IndexedEntry entry in _entries)
            {
                digest.Append(entry.File.RelativePath, entry.File.Length, entry.File.ContentHash);
            }

            return digest.GetHexAndReset();
        }

        private static int[] CreateEntryIndexByFile(int fileCount)
        {
            int[] entryIndexByFile = new int[fileCount];
            Array.Fill(entryIndexByFile, NO_ENTRY);
            return entryIndexByFile;
        }

        private bool WasQuietWhenListed(FileStamp listedStamp, long readLength) =>
            listedStamp.Length == readLength
            && listedStamp.LastWriteUtcTicks > 0
            && listedStamp.LastWriteUtcTicks < quietBeforeUtcTicks;

        private void AddEntry(IndexedEntry entry, bool isFresh, int fileIndex)
        {
            if (fileIndex != NO_ENTRY)
            {
                _entryIndexByFile[fileIndex] = _entries.Count;
            }

            _entries.Add(entry);
            _freshEntryFlags.Add(isFresh);
            WrittenFileCount++;
            WrittenByteCount += entry.File.Length;
        }

        private void ReadUnit(
            CaptureUnit unit,
            Span<long> lengths,
            Span<long> lastWriteUtcTicks,
            Span<int> bufferOffsets,
            Span<bool> streamedFlags,
            Span<byte> hashes)
        {
            int bufferOffset = 0;

            // The files of a unit are read in the same order every time, so two reads that agree show the unit at one moment.
            for (int memberIndex = 0; memberIndex < unit.FileCount; memberIndex++)
            {
                SaveFileEntry file = catalog.Files[unit.FirstFileIndex + memberIndex];
                Span<byte> hash = hashes.Slice(memberIndex * HASH_SIZE_BYTES, HASH_SIZE_BYTES);

                bufferOffsets[memberIndex] = bufferOffset;
                lengths[memberIndex] = capturer.ReadFile(file.FullPath, bufferOffset, hash, out lastWriteUtcTicks[memberIndex], out streamedFlags[memberIndex]);

                if (lengths[memberIndex] > 0 && !streamedFlags[memberIndex])
                {
                    bufferOffset = checked(bufferOffset + (int)lengths[memberIndex]);
                }
            }
        }

        private bool MatchesBaseline(CaptureUnit unit, ReadOnlySpan<long> lengths, ReadOnlySpan<byte> hashes)
        {
            for (int memberIndex = 0; memberIndex < unit.FileCount; memberIndex++)
            {
                int fileIndex = unit.FirstFileIndex + memberIndex;
                long length = lengths[memberIndex];

                if (length == BUSY_LENGTH || length != baselineLengths[fileIndex])
                {
                    return false;
                }

                ReadOnlySpan<byte> hash = hashes.Slice(memberIndex * HASH_SIZE_BYTES, HASH_SIZE_BYTES);
                ReadOnlySpan<byte> baselineHash = baselineHashes.AsSpan(fileIndex * HASH_SIZE_BYTES, HASH_SIZE_BYTES);

                if (length >= 0 && !hash.SequenceEqual(baselineHash))
                {
                    return false;
                }
            }

            return true;
        }

        private void StoreBaseline(CaptureUnit unit, ReadOnlySpan<long> lengths, ReadOnlySpan<byte> hashes)
        {
            for (int memberIndex = 0; memberIndex < unit.FileCount; memberIndex++)
            {
                int fileIndex = unit.FirstFileIndex + memberIndex;
                baselineLengths[fileIndex] = lengths[memberIndex];
                hashes.Slice(memberIndex * HASH_SIZE_BYTES, HASH_SIZE_BYTES)
                    .CopyTo(baselineHashes.AsSpan(fileIndex * HASH_SIZE_BYTES, HASH_SIZE_BYTES));
            }
        }

        private void WriteUnit(
            CaptureUnit unit,
            ReadOnlySpan<long> lengths,
            ReadOnlySpan<long> lastWriteUtcTicks,
            ReadOnlySpan<int> bufferOffsets,
            ReadOnlySpan<bool> streamedFlags,
            ReadOnlySpan<byte> hashes,
            bool mayBeReused)
        {
            for (int memberIndex = 0; memberIndex < unit.FileCount; memberIndex++)
            {
                int fileIndex = unit.FirstFileIndex + memberIndex;
                SaveFileEntry file = catalog.Files[fileIndex];
                long length = lengths[memberIndex];

                if (length < 0)
                {
                    // The files beside a database come and go as well, but any other one goes only when the save is deleted.
                    if (memberIndex == 0 && !SaveFileCatalog.IsTemporary(file))
                    {
                        throw new CaptureUnstableException($"{file.RelativePath} was deleted before it was copied, so the copy would not be whole.");
                    }

                    continue;
                }

                ReadOnlySpan<byte> hash = hashes.Slice(memberIndex * HASH_SIZE_BYTES, HASH_SIZE_BYTES);

                // The files of a database unit are written into in place while they stay open, so their stamps prove nothing.
                bool isReusable = mayBeReused && unit.FileCount == 1 && WasQuietWhenListed(file.Stamp, length);

                IndexedEntry entry = streamedFlags[memberIndex]
                    ? writer.WriteFileFromDisk(file.RelativePath, file.FullPath, file.Stamp, lastWriteUtcTicks[memberIndex], isReusable, length, hash)
                    : writer.WriteFile(file.RelativePath, capturer._buffer.AsSpan(bufferOffsets[memberIndex], (int)length), hash, file.Stamp, lastWriteUtcTicks[memberIndex], isReusable);

                AddEntry(entry, isFresh: true, fileIndex);
                ReadFileCount++;
            }
        }

        private string DescribeUnsettledUnits(List<int> unsettledUnitIndexes)
        {
            List<string> filePaths = new(REPORTED_UNSTABLE_FILE_COUNT);

            foreach (int unitIndex in unsettledUnitIndexes)
            {
                if (filePaths.Count == REPORTED_UNSTABLE_FILE_COUNT)
                {
                    break;
                }

                filePaths.Add(catalog.Files[catalog.Units[unitIndex].FirstFileIndex].RelativePath);
            }

            return $"{unsettledUnitIndexes.Count} file(s) kept changing for the whole capture, for example: {string.Join(", ", filePaths)}.";
        }
    }

    private SaveCaptureSettings Settings => settings;

    private long ReadFile(string fullPath, int bufferOffset, Span<byte> hash, out long lastWriteUtcTicks, out bool isStreamed)
    {
        lastWriteUtcTicks = 0;
        isStreamed = false;
        hash.Clear();

        SafeFileHandle handle;

        try
        {
            // Full sharing lets the game write, replace or delete the file while it is read.
            handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return ABSENT_LENGTH;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return BUSY_LENGTH;
        }

        using (handle)
        {
            try
            {
                lastWriteUtcTicks = File.GetLastWriteTimeUtc(handle).Ticks;
                long expectedLength = RandomAccess.GetLength(handle);

                if (expectedLength > settings.LargeFileThresholdBytes)
                {
                    isStreamed = true;
                    return HashByStreaming(handle, hash);
                }

                long totalRead = 0;

                while (true)
                {
                    // One spare byte beyond the expected length shows growth without a second round trip.
                    EnsureBufferCapacity(bufferOffset + Math.Max(totalRead, expectedLength) + 1);
                    int readCount = RandomAccess.Read(handle, _buffer.AsSpan((int)(bufferOffset + totalRead)), totalRead);

                    if (readCount == 0)
                    {
                        break;
                    }

                    totalRead += readCount;

                    if (totalRead > settings.LargeFileThresholdBytes)
                    {
                        // It grew past the limit while it was read, so the next round streams it.
                        return BUSY_LENGTH;
                    }
                }

                SHA256.HashData(_buffer.AsSpan(bufferOffset, (int)totalRead), hash);
                return totalRead;
            }
            catch (IOException)
            {
                return BUSY_LENGTH;
            }
        }
    }

    private long HashByStreaming(SafeFileHandle handle, Span<byte> hash)
    {
        _streamChunk ??= new byte[STREAM_CHUNK_BYTES];

        using IncrementalHash fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long totalRead = 0;

        while (true)
        {
            int readCount = RandomAccess.Read(handle, _streamChunk, totalRead);

            if (readCount == 0)
            {
                break;
            }

            fileHash.AppendData(_streamChunk.AsSpan(0, readCount));
            totalRead += readCount;
        }

        fileHash.GetHashAndReset(hash);
        return totalRead;
    }

    private void EnsureBufferCapacity(long requiredLength)
    {
        if (requiredLength <= _buffer.Length)
        {
            return;
        }

        if (requiredLength > Array.MaxLength)
        {
            throw new CaptureUnstableException("A group of files is too large to be held in memory.");
        }

        // Resize keeps the earlier files of the same unit, which are already in the buffer.
        Array.Resize(ref _buffer, (int)Math.Min(Math.Max(requiredLength, (long)_buffer.Length * 2), Array.MaxLength));
    }
}
