namespace BetterSaves.Infrastructure;

/// <summary>
/// A file counts as its bytes plus a fixed cost, since each file takes time of its own however small it is.
/// </summary>
internal sealed class WorkProgress
{
    public const int FULL_PERCENT = 100;

    private readonly long _fileCostBytes;
    private readonly long _totalWorkBytes;
    private long _doneFileCount;
    private long _doneByteCount;

    public WorkProgress(long totalFileCount, long totalByteCount, long fileCostBytes)
    {
        // The totals come from a backup, which can be damaged, and a total below zero must not turn the percent around.
        _fileCostBytes = Math.Max(fileCostBytes, 0);
        _totalWorkBytes = (Math.Max(totalFileCount, 0) * _fileCostBytes) + Math.Max(totalByteCount, 0);
    }

    public long DoneFileCount => Volatile.Read(ref _doneFileCount);

    public long DoneByteCount => Volatile.Read(ref _doneByteCount);

    public int Percent
    {
        get
        {
            if (_totalWorkBytes <= 0)
            {
                return 0;
            }

            long doneWorkBytes = (DoneFileCount * _fileCostBytes) + DoneByteCount;

            return (int)Math.Clamp(doneWorkBytes * FULL_PERCENT / _totalWorkBytes, 0, FULL_PERCENT);
        }
    }

    /// <summary>
    /// The callback must be called on one thread only.
    /// </summary>
    public Action? CreatePercentReporter(Action<int>? reportPercent)
    {
        if (reportPercent is null)
        {
            return null;
        }

        int reportedPercent = -1;

        return () =>
        {
            // It stops one short of 100, since what follows the counted work, such as a check, belongs to the last percent.
            int percent = Math.Min(Percent, FULL_PERCENT - 1);

            if (percent != reportedPercent)
            {
                reportedPercent = percent;
                reportPercent(percent);
            }
        };
    }

    public void AddFile() => Interlocked.Increment(ref _doneFileCount);

    public void AddBytes(long byteCount) => Interlocked.Add(ref _doneByteCount, byteCount);
}
