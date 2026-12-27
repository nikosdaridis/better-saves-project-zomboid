using System.Collections.Concurrent;
using BetterSaves.Domain;
using BetterSaves.Infrastructure;

namespace BetterSaves.Watching;

public sealed class SaveActivityMonitor : IDisposable
{
    private const int EVENT_BUFFER_BYTES = 64 * 1024;

    private static readonly char[] PATH_SEPARATORS = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    // The key is the start of an event's path, `GameMode\SaveName`.
    private readonly ConcurrentDictionary<string, long> _lastActivityUtcTicksMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _savesRootPath;
    private readonly Action _onActivity;
    private readonly IBetterSavesLog _log;
    private readonly TimeProvider _timeProvider;
    private readonly FileSystemWatcher _fileSystemWatcher;
    private int _hasMissedEvents;
    private int _hasFailed;

    /// <summary>
    /// <paramref name="onActivity"/> is called for every event on a background thread, so it must return quickly.
    /// </summary>
    public SaveActivityMonitor(string savesRootPath, Action onActivity, IBetterSavesLog log, TimeProvider timeProvider)
    {
        _savesRootPath = savesRootPath;
        _onActivity = onActivity;
        _log = log;
        _timeProvider = timeProvider;

        _fileSystemWatcher = new FileSystemWatcher(savesRootPath)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = EVENT_BUFFER_BYTES,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
        };

        _fileSystemWatcher.Changed += OnFileSystemEvent;
        _fileSystemWatcher.Created += OnFileSystemEvent;
        _fileSystemWatcher.Deleted += OnFileSystemEvent;
        _fileSystemWatcher.Renamed += OnFileSystemEvent;
        _fileSystemWatcher.Error += OnError;
        _fileSystemWatcher.EnableRaisingEvents = true;
    }

    public string SavesRootPath => _savesRootPath;

    /// <summary>
    /// A failed monitor hears nothing more and must be replaced.
    /// </summary>
    public bool HasFailed => Volatile.Read(ref _hasFailed) != 0;

    public DateTimeOffset? GetLastActivityUtc(SaveIdentity identity) =>
        _lastActivityUtcTicksMap.TryGetValue(Path.Join(identity.GameMode, identity.SaveName), out long lastActivityUtcTicks)
            ? new DateTimeOffset(lastActivityUtcTicks, TimeSpan.Zero)
            : null;

    public List<SaveIdentity> GetSeenSaves()
    {
        List<SaveIdentity> seenSaves = [];

        foreach (string saveKey in _lastActivityUtcTicksMap.Keys)
        {
            int separatorIndex = saveKey.IndexOfAny(PATH_SEPARATORS);

            if (separatorIndex > 0 && SaveIdentity.TryCreate(saveKey[..separatorIndex], saveKey[(separatorIndex + 1)..], out SaveIdentity identity))
            {
                seenSaves.Add(identity);
            }
        }

        return seenSaves;
    }

    /// <summary>
    /// True once after events were lost, and the caller must then look at the folders itself.
    /// </summary>
    public bool ConsumeMissedEvents() => Interlocked.Exchange(ref _hasMissedEvents, 0) != 0;

    public void Dispose() => _fileSystemWatcher.Dispose();

    private void OnFileSystemEvent(object sender, FileSystemEventArgs eventArguments)
    {
        ReadOnlySpan<char> relativePath = eventArguments.Name;
        int gameModeEnd = relativePath.IndexOfAny(PATH_SEPARATORS);

        if (gameModeEnd <= 0)
        {
            return;
        }

        int saveNameLength = relativePath[(gameModeEnd + 1)..].IndexOfAny(PATH_SEPARATORS);

        if (saveNameLength == 0)
        {
            return;
        }

        // Windows reports a folder as changed even when it is only listed, and what changes inside has its own event.
        if (eventArguments.ChangeType == WatcherChangeTypes.Changed && (saveNameLength < 0 || IsSubdirectory(eventArguments)))
        {
            return;
        }

        ReadOnlySpan<char> saveKey = saveNameLength < 0 ? relativePath : relativePath[..(gameModeEnd + 1 + saveNameLength)];

        _lastActivityUtcTicksMap.GetAlternateLookup<ReadOnlySpan<char>>()[saveKey] = _timeProvider.GetUtcNow().UtcTicks;
        _onActivity();
    }

    /// <summary>
    /// No folder in a save has a dot in its name, so a file that the game just wrote is left alone.
    /// </summary>
    private static bool IsSubdirectory(FileSystemEventArgs eventArguments) =>
        !Path.HasExtension(eventArguments.Name) && Directory.Exists(eventArguments.FullPath);

    private void OnError(object sender, ErrorEventArgs errorArguments)
    {
        Exception exception = errorArguments.GetException();

        if (exception is InternalBufferOverflowException)
        {
            Interlocked.Exchange(ref _hasMissedEvents, 1);
        }
        else
        {
            Interlocked.Exchange(ref _hasFailed, 1);
            _log.Warning($"Listening to {_savesRootPath} stopped: {exception.Message}");
        }

        _onActivity();
    }
}
