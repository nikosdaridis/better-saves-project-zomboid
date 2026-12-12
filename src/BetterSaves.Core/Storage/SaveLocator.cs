using System.IO.Enumeration;
using BetterSaves.Configuration;
using BetterSaves.Domain;

namespace BetterSaves.Storage;

public static class SaveLocator
{
    public static List<SaveIdentity> ListSaves(BetterSavesPaths paths, BetterSavesOptions options)
    {
        List<SaveIdentity> saves = [];

        if (!Directory.Exists(paths.SavesRootPath))
        {
            return saves;
        }

        foreach (string gameModeDirectoryPath in Directory.EnumerateDirectories(paths.SavesRootPath))
        {
            string gameMode = Path.GetFileName(gameModeDirectoryPath);

            if (IsExcludedGameMode(gameMode, options))
            {
                continue;
            }

            foreach (string saveDirectoryPath in Directory.EnumerateDirectories(gameModeDirectoryPath))
            {
                if (SaveIdentity.TryCreate(gameMode, Path.GetFileName(saveDirectoryPath), out SaveIdentity identity))
                {
                    saves.Add(identity);
                }
            }
        }

        return saves;
    }

    public static bool IsExcludedGameMode(string gameMode, BetterSavesOptions options)
    {
        foreach (string excludedGameMode in options.ExcludedGameModes)
        {
            if (string.Equals(excludedGameMode, gameMode, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static DateTimeOffset? FindNewestWriteUtc(string saveDirectoryPath)
    {
        if (!Directory.Exists(saveDirectoryPath))
        {
            return null;
        }

        EnumerationOptions enumerationOptions = new()
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.None,
            IgnoreInaccessible = true
        };

        // The listing already carries each file's write time, so no file is opened and nothing is allocated per file.
        FileSystemEnumerable<long> writeTicksEnumerable = new(
            saveDirectoryPath,
            static (ref FileSystemEntry entry) => entry.LastWriteTimeUtc.UtcTicks,
            enumerationOptions)
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory
        };

        long newestWriteUtcTicks = 0;

        foreach (long writeUtcTicks in writeTicksEnumerable)
        {
            if (writeUtcTicks > newestWriteUtcTicks)
            {
                newestWriteUtcTicks = writeUtcTicks;
            }
        }

        return newestWriteUtcTicks == 0 ? null : new DateTimeOffset(newestWriteUtcTicks, TimeSpan.Zero);
    }
}
