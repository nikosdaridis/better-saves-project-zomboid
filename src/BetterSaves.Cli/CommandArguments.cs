using BetterSaves.Domain;

namespace BetterSaves.Cli;

internal sealed class CommandArguments
{
    public const string SAVE_OPTION = "--save";
    public const string BACKUP_OPTION = "--backup";

    private const string OPTION_PREFIX = "--";

    private readonly Dictionary<string, string> _valueMap = new(StringComparer.OrdinalIgnoreCase);

    public CommandArguments(ReadOnlySpan<string> arguments)
    {
        for (int argumentIndex = 0; argumentIndex < arguments.Length; argumentIndex++)
        {
            string argument = arguments[argumentIndex];

            if (!argument.StartsWith(OPTION_PREFIX, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected argument: {argument}");
            }

            bool hasValue = argumentIndex + 1 < arguments.Length && !arguments[argumentIndex + 1].StartsWith(OPTION_PREFIX, StringComparison.Ordinal);

            if (hasValue)
            {
                _valueMap[argument] = arguments[++argumentIndex];
            }
        }
    }

    public string? GetValue(string option) => _valueMap.GetValueOrDefault(option);

    /// <summary>
    /// Null means that the option was not given.
    /// </summary>
    public SaveIdentity? GetSave()
    {
        string? saveText = GetValue(SAVE_OPTION);

        if (saveText is null)
        {
            return null;
        }

        return SaveIdentity.TryParse(saveText, out SaveIdentity identity)
            ? identity
            : throw new ArgumentException($"{SAVE_OPTION} must be GameMode/SaveName, for example Sandbox/2026-11-20_12-54-40. Got: {saveText}");
    }
}
