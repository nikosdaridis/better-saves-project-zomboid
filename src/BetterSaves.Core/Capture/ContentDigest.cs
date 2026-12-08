using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace BetterSaves.Capture;

/// <summary>
/// Every backup stores this digest, so what goes into it must never change.
/// </summary>
internal sealed class ContentDigest : IDisposable
{
    public const int HASH_SIZE_BYTES = SHA256.HashSizeInBytes;

    private const int PATH_STACK_BUFFER_BYTES = 512;

    private readonly IncrementalHash _digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    public void Append(string relativePath, long length, ReadOnlySpan<byte> contentHash)
    {
        int maximumPathByteCount = Encoding.UTF8.GetMaxByteCount(relativePath.Length);
        byte[]? rentedPathBuffer = maximumPathByteCount <= PATH_STACK_BUFFER_BYTES ? null : ArrayPool<byte>.Shared.Rent(maximumPathByteCount);

        try
        {
            Span<byte> pathBytes = rentedPathBuffer is null ? stackalloc byte[PATH_STACK_BUFFER_BYTES] : rentedPathBuffer;
            int pathByteCount = Encoding.UTF8.GetBytes(relativePath, pathBytes);

            // The path length goes first, so no two different file lists feed the hash the same bytes.
            Span<byte> header = stackalloc byte[sizeof(int) + sizeof(long)];
            BinaryPrimitives.WriteInt32LittleEndian(header, pathByteCount);
            BinaryPrimitives.WriteInt64LittleEndian(header[sizeof(int)..], length);

            _digest.AppendData(header);
            _digest.AppendData(pathBytes[..pathByteCount]);
            _digest.AppendData(contentHash);
        }
        finally
        {
            if (rentedPathBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedPathBuffer);
            }
        }
    }

    public string GetHexAndReset()
    {
        Span<byte> digestBytes = stackalloc byte[HASH_SIZE_BYTES];
        _digest.GetHashAndReset(digestBytes);
        return Convert.ToHexStringLower(digestBytes);
    }

    public void Dispose() => _digest.Dispose();
}
