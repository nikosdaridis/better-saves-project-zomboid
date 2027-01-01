using MoonSharp.Interpreter;

namespace BetterSaves.Tests.GameIntegration;

/// <summary>
/// Runs BetterSavesText.lua without the rest of the mod.
/// </summary>
internal static class ModTexts
{
    public const string RULE_KEY = "PLURAL_RULE";

    private const string SCRIPT_FILE_NAME = "BetterSavesText.lua";
    private const string TABLE_NAME = "BetterSavesText";
    private const string ENGLISH_TABLE_NAME = "ENGLISH";
    private const string SHOWN_TABLE_NAME = "TEXT";
    private const int MEASURED_TEXT_ARGUMENT_INDEX = 2;

    public static Dictionary<string, string> EnglishTextMap { get; } = ReadTable(Load(), ENGLISH_TABLE_NAME);

    public static Table Load(GameTranslation? translation = null, FontMetrics? smallFont = null)
    {
        Script script = new();
        script.Globals["getTextOrNull"] = DynValue.NewCallback((_, arguments) => FindTranslation(translation, arguments));

        if (smallFont is not null)
        {
            Table textManager = new(script);
            textManager["MeasureStringX"] = DynValue.NewCallback((_, arguments) => DynValue.NewNumber(smallFont.Measure(arguments[MEASURED_TEXT_ARGUMENT_INDEX].String)));
            script.Globals["getTextManager"] = DynValue.NewCallback((_, _) => DynValue.NewTable(textManager));
            script.Globals["UIFont"] = new Table(script);
        }

        return Run(script);
    }

    public static Table Run(Script script)
    {
        script.DoString(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, SCRIPT_FILE_NAME)), codeFriendlyName: SCRIPT_FILE_NAME);
        return script.Globals.Get(TABLE_NAME).Table;
    }

    public static Dictionary<string, string> ReadShownTexts(Table texts) => ReadTable(texts, SHOWN_TABLE_NAME);

    public static DynValue FindTranslation(GameTranslation? translation, CallbackArguments arguments) =>
        translation?.Find(arguments[0].String, [.. arguments.GetArray(1).Select(static argument => argument.String)]) is string text ? DynValue.NewString(text) : DynValue.Nil;

    private static Dictionary<string, string> ReadTable(Table texts, string tableName) =>
        texts.Get(tableName).Table.Pairs.Where(static pair => pair.Value.IsNotNil()).ToDictionary(static pair => pair.Key.String, static pair => pair.Value.String);
}
