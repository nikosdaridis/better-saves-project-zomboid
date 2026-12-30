using System.Text;
using System.Text.Json;
using BetterSaves.Configuration;

namespace BetterSaves.GameIntegration;

/// <summary>
/// No folder path may join these settings, so nothing typed in the game can send the backups elsewhere.
/// </summary>
internal static class InGameSettings
{
    private const string ON_TEXT = "on";
    private const string OFF_TEXT = "off";
    private const string CHANGE_ARROW = " -> ";
    private const string CHANGE_SEPARATOR = ", ";

    private static readonly SettingBinding[] BINDINGS =
    [
        ForNumber(
            ModProtocol.BACKUP_INTERVAL_KEY,
            nameof(BetterSavesOptions.BackupIntervalSeconds),
            static options => options.BackupIntervalSeconds,
            static (options, seconds) => options with { BackupIntervalSeconds = seconds }),
        ForNumber(
            ModProtocol.MAX_BACKUP_COUNT_KEY,
            nameof(BetterSavesOptions.MaxBackupCount),
            static options => options.MaxBackupCount,
            static (options, count) => options with { MaxBackupCount = count }),
        ForNumber(
            ModProtocol.DAILY_BACKUP_COUNT_KEY,
            nameof(BetterSavesOptions.DailyBackupCount),
            static options => options.DailyBackupCount,
            static (options, count) => options with { DailyBackupCount = count }),
        // A mod before 1.0.4 still has this switch, and waits until the change of it is taken.
        ForFlag(
            ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY,
            ModProtocol.SAVE_GAME_BEFORE_BACKUP_KEY,
            static _ => true,
            static (options, _) => options),
        ForFlag(
            ModProtocol.SHOW_NOTICES_KEY,
            nameof(BetterSavesOptions.ShowInGameNotices),
            static options => options.ShowInGameNotices,
            static (options, areShown) => options with { ShowInGameNotices = areShown }),
        ForFlag(
            ModProtocol.DELETE_BACKUPS_OF_DELETED_GAMES_KEY,
            nameof(BetterSavesOptions.DeleteBackupsOfDeletedGames),
            static options => options.DeleteBackupsOfDeletedGames,
            static (options, areDeleted) => options with { DeleteBackupsOfDeletedGames = areDeleted }),
        ForFlag(
            ModProtocol.UPDATE_AUTOMATICALLY_KEY,
            nameof(BetterSavesOptions.UpdateAutomatically),
            static options => options.UpdateAutomatically,
            static (options, isUpdated) => options with { UpdateAutomatically = isUpdated })
    ];

    public static void AppendTo(List<KeyValuePair<string, string>> pairs, BetterSavesOptions options)
    {
        foreach (SettingBinding binding in BINDINGS)
        {
            pairs.Add(new KeyValuePair<string, string>(binding.Key, binding.ToProtocolText(options)));
        }
    }

    public static bool HasAny(Dictionary<string, string> valueMap)
    {
        foreach (SettingBinding binding in BINDINGS)
        {
            if (binding.IsIn(valueMap))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The caller must still bring the result into the allowed ranges.
    /// </summary>
    public static BetterSavesOptions Take(BetterSavesOptions options, Dictionary<string, string> valueMap)
    {
        BetterSavesOptions changedOptions = options;

        foreach (SettingBinding binding in BINDINGS)
        {
            changedOptions = binding.Take(changedOptions, valueMap);
        }

        return changedOptions;
    }

    public static string DescribeChanges(BetterSavesOptions before, BetterSavesOptions after)
    {
        StringBuilder description = new();

        foreach (SettingBinding binding in BINDINGS)
        {
            string textBefore = binding.ToLogText(before);
            string textAfter = binding.ToLogText(after);

            if (textBefore == textAfter)
            {
                continue;
            }

            if (description.Length > 0)
            {
                description.Append(CHANGE_SEPARATOR);
            }

            description.Append(binding.SettingName).Append(' ').Append(textBefore).Append(CHANGE_ARROW).Append(textAfter);
        }

        return description.ToString();
    }

    private static SettingBinding ForNumber(
        string key,
        string propertyName,
        Func<BetterSavesOptions, int> read,
        Func<BetterSavesOptions, int, BetterSavesOptions> write) => new(
            key,
            JsonNamingPolicy.CamelCase.ConvertName(propertyName),
            options => ModProtocol.ToText(read(options)),
            options => ModProtocol.ToText(read(options)),
            valueMap => ModProtocol.ReadOptionalInteger(valueMap, key) is not null,
            (options, valueMap) => ModProtocol.ReadOptionalInteger(valueMap, key) is int number ? write(options, number) : options);

    private static SettingBinding ForFlag(
        string key,
        string propertyName,
        Func<BetterSavesOptions, bool> read,
        Func<BetterSavesOptions, bool, BetterSavesOptions> write) => new(
            key,
            JsonNamingPolicy.CamelCase.ConvertName(propertyName),
            options => ModProtocol.ToText(read(options)),
            options => read(options) ? ON_TEXT : OFF_TEXT,
            valueMap => ModProtocol.ReadOptionalFlag(valueMap, key) is not null,
            (options, valueMap) => ModProtocol.ReadOptionalFlag(valueMap, key) is bool flag ? write(options, flag) : options);

    private sealed record SettingBinding(
        string Key,
        string SettingName,
        Func<BetterSavesOptions, string> ToProtocolText,
        Func<BetterSavesOptions, string> ToLogText,
        Func<Dictionary<string, string>, bool> IsIn,
        Func<BetterSavesOptions, Dictionary<string, string>, BetterSavesOptions> Take);
}
