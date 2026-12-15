using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using BetterSaves.Capture;
using BetterSaves.Infrastructure;
using BetterSaves.Storage;

namespace BetterSaves.Restore;

internal sealed record UnpackedBackup(int FileCount, long ByteCount, string ContentDigest);

internal readonly record struct UnpackedFiles(int FileCount, long ByteCount);

/// <summary>
/// Only the calling thread reads the archive and reports progress, while several threads write the files.
/// </summary>
internal static class BackupUnpacker
{
    public const int WRITER_COUNT = 4;
    public const long FILE_COST_BYTES = 64 * 1024;

    private const int QUEUED_FILE_MAXIMUM_BYTES = 1024 * 1024;
    private const int QUEUED_FILES_PER_WRITER = 8;
    private const int COPY_CHUNK_BYTES = 1024 * 1024;
    private const string WRITER_THREAD_NAME = "Better Saves unpacker";
    private const char ARCHIVE_SEPARATOR = '/';
    private const string PARENT_DIRECTORY_SEGMENT = "..";
    private const string CURRENT_DIRECTORY_SEGMENT = ".";

    private static readonly TimeSpan WRITER_WAIT_INTERVAL = TimeSpan.FromMilliseconds(50);

    // Among them are the backslash and the colon, so a name cannot hide a drive or an alternate stream.
    private static readonly SearchValues<char> INVALID_NAME_CHARACTERS = SearchValues.Create(Path.GetInvalidFileNameChars());

    public static UnpackedBackup Unpack(
        string backupFilePath,
        string destinationDirectoryPath,
        int writerCount,
        WorkProgress progress,
        Action? onProgress,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(writerCount, 1);

        using FileStream archiveFile = new(backupFilePath, FileMode.Open, FileAccess.Read, BackupVerifier.ARCHIVE_READ_SHARE, COPY_CHUNK_BYTES, FileOptions.SequentialScan);
        using ZipArchive archive = new(archiveFile, ZipArchiveMode.Read);
        using ContentDigest digest = new();

        // Declared last, so it is disposed first and no writer is left when the archive is closed or the folder removed.
        using UnpackRun run = new(destinationDirectoryPath, writerCount, progress, onProgress, cancellationToken);
        Span<byte> contentHash = stackalloc byte[ContentDigest.HASH_SIZE_BYTES];

        foreach (ZipArchiveEntry archiveEntry in archive.Entries)
        {
            run.ThrowIfStopped();

            if (BackupVerifier.IsMetadataEntry(archiveEntry))
            {
                continue;
            }

            if (BackupVerifier.IsDirectoryEntry(archiveEntry))
            {
                run.CreateDirectory(archiveEntry.FullName);
                continue;
            }

            long fileLength = run.UnpackFile(archiveEntry, contentHash);
            digest.Append(archiveEntry.FullName, fileLength, contentHash);
        }

        UnpackedFiles unpackedFiles = run.Finish();
        return new UnpackedBackup(unpackedFiles.FileCount, unpackedFiles.ByteCount, digest.GetHexAndReset());
    }

    public static UnpackedFiles UnpackFiles(
        ZipArchive archive,
        IReadOnlyList<ArchivedFile> files,
        string destinationDirectoryPath,
        int writerCount,
        WorkProgress progress,
        Action? onProgress,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(writerCount, 1);

        using UnpackRun run = new(destinationDirectoryPath, writerCount, progress, onProgress, cancellationToken);
        Span<byte> contentHash = stackalloc byte[ContentDigest.HASH_SIZE_BYTES];

        foreach (ArchivedFile file in files)
        {
            run.ThrowIfStopped();

            ZipArchiveEntry archiveEntry = archive.GetEntry(file.RelativePath)
                ?? throw new InvalidDataException($"The backup lists {file.RelativePath} but does not hold it.");
            long fileLength = run.UnpackFile(archiveEntry, contentHash);

            if (fileLength != file.Length || !contentHash.SequenceEqual(file.ContentHash))
            {
                throw new InvalidDataException($"The backup's copy of {file.RelativePath} is damaged: it is not what the backup read from the save.");
            }
        }

        return run.Finish();
    }

    public static string ToRootPath(string directoryPath) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath)) + Path.DirectorySeparatorChar;

    /// <summary>
    /// Takes a root from <see cref="ToRootPath"/>, whose closing separator keeps a sibling folder from passing the check.
    /// </summary>
    public static string ResolveInside(string destinationRootPath, string entryName)
    {
        string destinationPath;

        try
        {
            destinationPath = Path.GetFullPath(Path.Combine(destinationRootPath, entryName));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"The backup holds an entry with a name no file can have: {entryName}", exception);
        }

        if (!destinationPath.StartsWith(destinationRootPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The backup holds an entry that points outside the save: {entryName}");
        }

        return destinationPath;
    }

    public static bool IsPlainRelativePath(string relativePath)
    {
        ReadOnlySpan<char> path = relativePath;

        if (path.IsEmpty || Path.IsPathRooted(path))
        {
            return false;
        }

        foreach (Range segmentRange in path.Split(ARCHIVE_SEPARATOR))
        {
            ReadOnlySpan<char> segment = path[segmentRange];

            if (segment.IsEmpty
                || segment.SequenceEqual(PARENT_DIRECTORY_SEGMENT)
                || segment.SequenceEqual(CURRENT_DIRECTORY_SEGMENT)
                || segment.ContainsAny(INVALID_NAME_CHARACTERS))
            {
                return false;
            }
        }

        return true;
    }

    private static long QueueFile(ZipArchiveEntry archiveEntry, string destinationPath, WriterPool writers, Span<byte> contentHash)
    {
        int declaredLength = (int)archiveEntry.Length;
        byte[] content = ArrayPool<byte>.Shared.Rent(declaredLength);
        bool isHandedOver = false;

        try
        {
            int fileLength;

            using (Stream entryStream = archiveEntry.Open())
            {
                fileLength = ReadWholeFile(entryStream, content.AsSpan(0, declaredLength), archiveEntry.FullName);
            }

            SHA256.HashData(content.AsSpan(0, fileLength), contentHash);
            writers.Add(new WriteJob(destinationPath, content, fileLength, archiveEntry.LastWriteTime.DateTime));
            isHandedOver = true;

            return fileLength;
        }
        finally
        {
            // Once a writer has the file, the writer gives the memory back.
            if (!isHandedOver)
            {
                ArrayPool<byte>.Shared.Return(content);
            }
        }
    }

    /// <summary>
    /// A file shorter than the archive announced comes back shorter, and the caller's check refuses it.
    /// </summary>
    private static int ReadWholeFile(Stream entryStream, Span<byte> content, string entryName)
    {
        int fileLength = 0;

        while (fileLength < content.Length)
        {
            int readCount = entryStream.Read(content[fileLength..]);

            if (readCount == 0)
            {
                return fileLength;
            }

            fileLength += readCount;
        }

        Span<byte> oneMoreByte = stackalloc byte[1];

        if (entryStream.Read(oneMoreByte) > 0)
        {
            throw new InvalidDataException($"The backup holds more of {entryName} than it says it does.");
        }

        return fileLength;
    }

    private static long WriteLargeFile(
        ZipArchiveEntry archiveEntry,
        string destinationPath,
        byte[] copyChunk,
        IncrementalHash fileHash,
        WorkProgress progress,
        WriterPool writers,
        Action? onProgress,
        Span<byte> contentHash)
    {
        long fileLength = 0;

        using (Stream entryStream = archiveEntry.Open())
        using (SafeFileHandle fileHandle = File.OpenHandle(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            int readCount;

            while ((readCount = entryStream.Read(copyChunk, 0, COPY_CHUNK_BYTES)) > 0)
            {
                writers.ThrowIfFailed();

                ReadOnlySpan<byte> chunk = copyChunk.AsSpan(0, readCount);

                RandomAccess.Write(fileHandle, chunk, fileLength);
                fileHash.AppendData(chunk);
                fileLength += readCount;
                progress.AddBytes(readCount);
                onProgress?.Invoke();
            }

            SetWriteTime(fileHandle, archiveEntry.LastWriteTime.DateTime);
        }

        fileHash.GetHashAndReset(contentHash);
        progress.AddFile();

        return fileLength;
    }

    private static void SetWriteTime(SafeFileHandle fileHandle, DateTime lastWriteTime) =>
        File.SetLastWriteTime(fileHandle, lastWriteTime);

    private sealed record WriteJob(string FilePath, byte[] Content, int Length, DateTime LastWriteTime);

    private sealed class UnpackRun : IDisposable
    {
        private readonly string _destinationRootPath;
        private readonly WorkProgress _progress;
        private readonly Action? _onProgress;
        private readonly CancellationToken _cancellationToken;
        private readonly byte[] _copyChunk;
        private readonly IncrementalHash _fileHash;
        private readonly WriterPool _writers;
        private string? _lastCreatedDirectoryPath;
        private int _readFileCount;
        private long _readByteCount;
        private int _largeFileCount;
        private long _largeByteCount;

        public UnpackRun(string destinationDirectoryPath, int writerCount, WorkProgress progress, Action? onProgress, CancellationToken cancellationToken)
        {
            _destinationRootPath = ToRootPath(destinationDirectoryPath);
            _progress = progress;
            _onProgress = onProgress;
            _cancellationToken = cancellationToken;
            _copyChunk = ArrayPool<byte>.Shared.Rent(COPY_CHUNK_BYTES);
            _fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            try
            {
                _writers = new WriterPool(writerCount, progress, cancellationToken);
            }
            catch (Exception)
            {
                _fileHash.Dispose();
                ArrayPool<byte>.Shared.Return(_copyChunk);
                throw;
            }
        }

        public void ThrowIfStopped()
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _writers.ThrowIfFailed();
        }

        public void CreateDirectory(string entryName) =>
            Directory.CreateDirectory(ResolveInside(_destinationRootPath, entryName));

        public long UnpackFile(ZipArchiveEntry archiveEntry, Span<byte> contentHash)
        {
            string destinationPath = ResolveInside(_destinationRootPath, archiveEntry.FullName);
            string? parentDirectoryPath = Path.GetDirectoryName(destinationPath);

            if (parentDirectoryPath is not null && parentDirectoryPath != _lastCreatedDirectoryPath)
            {
                Directory.CreateDirectory(parentDirectoryPath);
                _lastCreatedDirectoryPath = parentDirectoryPath;
            }

            long fileLength;

            if (archiveEntry.Length <= QUEUED_FILE_MAXIMUM_BYTES)
            {
                fileLength = QueueFile(archiveEntry, destinationPath, _writers, contentHash);
            }
            else
            {
                fileLength = WriteLargeFile(archiveEntry, destinationPath, _copyChunk, _fileHash, _progress, _writers, _onProgress, contentHash);
                _largeFileCount++;
                _largeByteCount += fileLength;
            }

            _readFileCount++;
            _readByteCount += fileLength;
            _onProgress?.Invoke();

            return fileLength;
        }

        public UnpackedFiles Finish()
        {
            _writers.Finish(_onProgress);

            long writtenFileCount = _writers.WrittenFileCount + _largeFileCount;
            long writtenByteCount = _writers.WrittenByteCount + _largeByteCount;

            if (writtenFileCount != _readFileCount || writtenByteCount != _readByteCount)
            {
                throw new IOException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Only {writtenFileCount} of {_readFileCount} unpacked files and {writtenByteCount} of {_readByteCount} bytes reached the disk."));
            }

            return new UnpackedFiles(_readFileCount, _readByteCount);
        }

        public void Dispose()
        {
            _writers.Dispose();
            _fileHash.Dispose();
            ArrayPool<byte>.Shared.Return(_copyChunk);
        }
    }

    private sealed class WriterPool : IDisposable
    {
        private readonly BlockingCollection<WriteJob> _jobs;
        private readonly CancellationTokenSource _stopSource;
        private readonly WorkProgress _progress;
        private readonly Thread[] _threads;
        private ExceptionDispatchInfo? _failure;
        private long _writtenFileCount;
        private long _writtenByteCount;

        public WriterPool(int writerCount, WorkProgress progress, CancellationToken cancellationToken)
        {
            _jobs = new BlockingCollection<WriteJob>(writerCount * QUEUED_FILES_PER_WRITER);
            _stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _progress = progress;
            _threads = new Thread[writerCount];
            int startedCount = 0;

            try
            {
                for (int writerIndex = 0; writerIndex < writerCount; writerIndex++)
                {
                    _threads[writerIndex] = new Thread(WriteQueuedFiles) { IsBackground = true, Name = $"{WRITER_THREAD_NAME} {writerIndex + 1}" };
                    _threads[writerIndex].Start();
                    startedCount++;
                }
            }
            catch (Exception)
            {
                _stopSource.Cancel();

                for (int startedIndex = 0; startedIndex < startedCount; startedIndex++)
                {
                    _threads[startedIndex].Join();
                }

                _jobs.Dispose();
                _stopSource.Dispose();
                throw;
            }
        }

        public long WrittenFileCount => Interlocked.Read(ref _writtenFileCount);

        public long WrittenByteCount => Interlocked.Read(ref _writtenByteCount);

        public void ThrowIfFailed() => ThrowFailure();

        public void Add(WriteJob job)
        {
            try
            {
                _jobs.Add(job, _stopSource.Token);
            }
            catch (OperationCanceledException)
            {
                ThrowFailure();
                throw;
            }
        }

        public void Finish(Action? onProgress)
        {
            _jobs.CompleteAdding();

            foreach (Thread thread in _threads)
            {
                while (!thread.Join(WRITER_WAIT_INTERVAL))
                {
                    onProgress?.Invoke();
                }
            }

            onProgress?.Invoke();
            ThrowFailure();

            // Writers that were stopped left files unwritten, so a stop must never look like being done.
            _stopSource.Token.ThrowIfCancellationRequested();
        }

        public void Dispose()
        {
            _stopSource.Cancel();

            foreach (Thread thread in _threads)
            {
                thread.Join();
            }

            while (_jobs.TryTake(out WriteJob? unwrittenJob))
            {
                ArrayPool<byte>.Shared.Return(unwrittenJob.Content);
            }

            _jobs.Dispose();
            _stopSource.Dispose();
        }

        private void ThrowFailure() => Volatile.Read(ref _failure)?.Throw();

        private void WriteQueuedFiles()
        {
            try
            {
                foreach (WriteJob job in _jobs.GetConsumingEnumerable(_stopSource.Token))
                {
                    try
                    {
                        WriteFile(job);
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(job.Content);
                    }

                    Interlocked.Increment(ref _writtenFileCount);
                    Interlocked.Add(ref _writtenByteCount, job.Length);
                    _progress.AddBytes(job.Length);
                    _progress.AddFile();
                }
            }
            catch (OperationCanceledException) when (_stopSource.IsCancellationRequested)
            {
                // Stopped, by the caller or because another writer failed.
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref _failure, ExceptionDispatchInfo.Capture(exception), null);
                _stopSource.Cancel();
            }
        }

        private static void WriteFile(WriteJob job)
        {
            using SafeFileHandle fileHandle = File.OpenHandle(job.FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

            RandomAccess.Write(fileHandle, job.Content.AsSpan(0, job.Length), fileOffset: 0);
            SetWriteTime(fileHandle, job.LastWriteTime);
        }
    }
}
