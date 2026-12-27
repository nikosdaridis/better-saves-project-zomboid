using System.Security.Cryptography;
using System.Text;

namespace BetterSaves.Infrastructure;

/// <summary>
/// It must be released on the thread that took it.
/// </summary>
public sealed class CrossProcessLock : IDisposable
{
    private const string NAME_PREFIX = "BetterSaves";
    private const int NAME_HASH_LENGTH = 16;

    private readonly Mutex _mutex;

    private CrossProcessLock(Mutex mutex) => _mutex = mutex;

    /// <summary>
    /// Throws <see cref="TimeoutException"/> when another process or thread holds it for the whole wait.
    /// </summary>
    public static CrossProcessLock Acquire(string purpose, string guardedDirectoryPath, TimeSpan timeout)
    {
        Mutex mutex = new(initiallyOwned: false, BuildName(purpose, guardedDirectoryPath));

        try
        {
            if (!mutex.WaitOne(timeout))
            {
                mutex.Dispose();
                throw new TimeoutException($"Another Better Saves process is still working on {guardedDirectoryPath}.");
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous holder ended without releasing it, and the lock now belongs to this thread.
        }

        return new CrossProcessLock(mutex);
    }

    /// <summary>
    /// True while any process, this one included, holds the lock or waits for it.
    /// </summary>
    public static bool IsHeld(string purpose, string guardedDirectoryPath)
    {
        try
        {
            if (!Mutex.TryOpenExisting(BuildName(purpose, guardedDirectoryPath), out Mutex? existingMutex))
            {
                return false;
            }

            existingMutex.Dispose();
        }
        catch (UnauthorizedAccessException)
        {
            // Its holder runs as administrator and this program does not.
        }

        return true;
    }

    public void Dispose()
    {
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    internal static string BuildName(string purpose, string guardedDirectoryPath)
    {
        // The path itself cannot be a lock name, since it holds separators and may be longer than a name can be.
        string normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(guardedDirectoryPath)).ToUpperInvariant();
        string pathHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)))[..NAME_HASH_LENGTH];

        return $"{NAME_PREFIX}.{purpose}.{pathHash}";
    }
}
