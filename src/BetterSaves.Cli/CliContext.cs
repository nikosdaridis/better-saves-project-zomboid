using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Infrastructure;
using BetterSaves.Restore;
using BetterSaves.Storage;
using BetterSaves.Watching;

namespace BetterSaves.Cli;

internal static class ExitCodes
{
    public const int OK = 0;
    public const int FAILED = 1;
    public const int USAGE = 2;
}

internal sealed class CliContext
{
    private const string LOG_FILE_PREFIX = "cli";

    private CliContext(BetterSavesOptions options, BetterSavesPaths paths, IBetterSavesLog log)
    {
        Options = options;
        Paths = paths;
        Log = log;
        Repository = new BackupRepository(paths, options, log, TimeProvider.System);
        Restorer = new SaveRestorer(paths, Repository, log);
    }

    public BetterSavesOptions Options { get; }

    public BetterSavesPaths Paths { get; }

    public IBetterSavesLog Log { get; }

    public BackupRepository Repository { get; }

    public SaveRestorer Restorer { get; }

    public static CliContext Create()
    {
        string homeDirectoryPath = BetterSavesPaths.ResolveHomeDirectoryPath();
        BetterSavesOptions options = BetterSavesOptionsStore.LoadOrCreate(BetterSavesPaths.GetConfigurationFilePath(homeDirectoryPath));
        BetterSavesPaths paths = BetterSavesPaths.Resolve(homeDirectoryPath, options);
        FileLog log = new(paths.LogDirectoryPath, LOG_FILE_PREFIX, TimeProvider.System);
        log.DeleteOldFiles(options.LogRetentionDays);

        return new CliContext(options, paths, log);
    }

    public List<SaveIdentity> ListKnownSaves()
    {
        List<SaveIdentity> knownSaves = SaveLocator.ListSaves(Paths, Options);
        HashSet<SaveIdentity> knownSaveSet = [.. knownSaves];

        foreach (SaveIdentity saveWithBackups in Repository.ListSavesWithBackups())
        {
            if (knownSaveSet.Add(saveWithBackups))
            {
                knownSaves.Add(saveWithBackups);
            }
        }

        knownSaves.Sort(static (leftSave, rightSave) => string.Compare(leftSave.ToString(), rightSave.ToString(), StringComparison.OrdinalIgnoreCase));
        return knownSaves;
    }

    /// <summary>
    /// Null when no watcher runs, and an empty status when it has written none yet.
    /// </summary>
    public WatcherStatus? FindRunningWatcher() =>
        WatcherService.IsRunningFor(Paths.HomeDirectoryPath)
            ? WatcherStatusStore.TryRead(Paths.StatusFilePath) ?? new WatcherStatus()
            : null;

    public GameProcessInfo? FindGame() => GameProcessProbe.Find(Options.GameProcessName);
}
