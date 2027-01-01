using System.Reflection;
using System.Text;
using BetterSaves.Watching;
using MoonSharp.Interpreter;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModLanguageTests
{
    private const string WATCHER_SOURCE_FILE_NAME = "WatcherService.cs";
    private const string WATCHER_SENTENCE_NAME_END = "_TEXT";

    private const int LANGUAGE_COUNT = 27;
    private const string NORMAL_TEXT_SIZE = "1x";
    private const string SIMPLIFIED_CHINESE = "CN";
    private const string THAI = "TH";

    // English stands in the script, and STREW is a joke of the game's makers.
    private static readonly string[] LANGUAGES_WITHOUT_A_FOLDER = ["EN", "STREW"];

    private const string LETTER_PAIRS_KEY = "LETTER_PAIRS";
    private const string MONTH_KEY_START = "MONTH_";
    private const string HELPER_KEY_START = "HELPER_";
    private const string ONE_FORM = "_ONE";
    private const string FEW_FORM = "_FEW";

    private const string DOTS = "...";
    private const string FULL_STOP = ".";

    // These are no sentences, and an abbreviation in one of them can end with a dot.
    private static readonly string[] KEY_STARTS_WITHOUT_AN_END = ["DECIMAL_SIGN", MONTH_KEY_START, "AGE_", "SPAN_", "SIZE_"];

    // The rules in PLURAL_FORM_MAP of BetterSavesText.lua, with the forms that each takes besides the usual one.
    private static readonly Dictionary<string, string[]> FORMS_BY_RULE_MAP = new()
    {
        ["SAME"] = [],
        ["ENGLISH"] = [ONE_FORM],
        ["FRENCH"] = [ONE_FORM],
        ["RUSSIAN"] = [ONE_FORM, FEW_FORM],
        ["POLISH"] = [ONE_FORM, FEW_FORM],
        ["CZECH"] = [ONE_FORM, FEW_FORM],
        ["ROMANIAN"] = [ONE_FORM, FEW_FORM]
    };

    private static readonly (string SentenceKey, string ButtonKey)[] BUTTONS_NAMED_IN_A_SENTENCE =
    [
        ("SETUP_LEFT", "FINISH_SETUP"),
        ("PRESS_INSTALL_AGAIN", "INSTALL_AGAIN"),
        ("HELPER_BACKUPS_NOT_RECYCLED", "OPEN_FOLDER")
    ];

    // Each stands somewhere outside the game under this one name, for everyone.
    private static readonly (string SentenceKey, string Name)[] NAMES_THAT_STAY_ENGLISH =
    [
        ("REPORT_COPIED", "Report a problem"),
        ("HOW_TO_START", "Better Saves - Start"),
        ("OPTION_WINDOWS_HOVER", "Better Saves - Start")
    ];

    private static readonly string[] PRODUCT_NAMES = ["Better Saves", "Windows", "GitHub", "Steam"];

    private static readonly string[] TEXT_SIZES = [InstalledGame.SMALLEST_TEXT_SIZE, NORMAL_TEXT_SIZE, "2x", "3x", "4x"];

    private static readonly Dictionary<string, string> ENGLISH_TEXT_MAP = ModTexts.EnglishTextMap;

    // Behind these the helper puts what Windows said.
    private const string PLACE_AT_THE_END = "%1";
    private const string WHAT_WINDOWS_SAID = "The disk is 100% full.";

    public static TheoryData<string> Languages => new(GameTranslation.Languages);

    [Fact]
    public void EveryLanguageIsInTheMod() => Assert.Equal(LANGUAGE_COUNT, GameTranslation.Languages.Count);

    [InstalledGameFact]
    public void TheModSpeaksEveryLanguageOfTheInstalledGame() =>
        Assert.Equal(InstalledGame.ReadLanguages().Except(LANGUAGES_WITHOUT_A_FOLDER), GameTranslation.Languages);

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheGameCanReadTheFilesOfTheLanguage(string language)
    {
        UTF8Encoding strictEncoding = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        foreach (string fileName in new[] { GameTranslation.TEXTS_FILE_NAME, GameTranslation.MOD_LIST_FILE_NAME })
        {
            byte[] bytes = GameTranslation.ReadBytes(language, fileName);

            // The game's own reader takes no byte order mark.
            Assert.Equal((byte)'{', bytes[0]);
            Assert.NotEmpty(strictEncoding.GetString(bytes));
            Assert.All(GameTranslation.ReadFile(language, fileName), static text => Assert.NotEmpty(text.Value));
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheLanguageHasEveryTextOfTheModAndNoOther(string language)
    {
        Dictionary<string, string> textMap = ReadLanguage(language);
        string[] forms = FORMS_BY_RULE_MAP[textMap[ModTexts.RULE_KEY]];
        HashSet<string> expectedKeySet = [.. ENGLISH_TEXT_MAP.Keys.Where(static key => !key.EndsWith(ONE_FORM, StringComparison.Ordinal))];
        expectedKeySet.UnionWith(ListCountedNames().SelectMany(name => forms.Select(form => name + form)));

        if (language == SIMPLIFIED_CHINESE)
        {
            expectedKeySet.Add(LETTER_PAIRS_KEY);
        }

        Assert.Equal(expectedKeySet.Order(StringComparer.Ordinal), textMap.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryTextFillsInWhatTheEnglishOneDoes(string language) => Assert.All(ReadShownTexts(language), text =>
    {
        // The game takes two of the signs for one.
        string shownText = text.Value.Replace("%%", "\0", StringComparison.Ordinal);

        Assert.Equal(ListPlaces(FindEnglishText(text.Key)), ListPlaces(shownText));
        Assert.Equal(shownText.Count(static letter => letter == '%'), ListPlaces(shownText).Count);
    });

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryTextEndsAsTheEnglishOneDoes(string language) => Assert.All(ReadTextsWithAnEnd(language), text =>
    {
        string englishEnd = FindEnd(FindEnglishText(text.Key));

        // Thai has no full stop.
        Assert.Equal(language == THAI && englishEnd == FULL_STOP ? string.Empty : englishEnd, FindEnd(text.Value));
    });

    [Theory]
    [MemberData(nameof(Languages))]
    public void NoTextHasASpaceTooMany(string language) => Assert.All(ReadShownTexts(language), static text =>
    {
        Assert.Equal(text.Value.Trim(), text.Value);
        Assert.DoesNotContain("  ", text.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(text.Value, static letter => char.IsControl(letter));
    });

    [Theory]
    [MemberData(nameof(Languages))]
    public void NoSentenceIsLeftInEnglish(string language) => Assert.All(
        ReadTextsWithAnEnd(language).Where(static text => FindEnd(FindEnglishText(text.Key)).Length > 0),
        static text => Assert.NotEqual(FindEnglishText(text.Key), text.Value));

    [Theory]
    [MemberData(nameof(Languages))]
    public void AButtonInASentenceIsCalledAsOnTheScreen(string language)
    {
        Dictionary<string, string> textMap = ReadLanguage(language);

        Assert.All(BUTTONS_NAMED_IN_A_SENTENCE, names => Assert.Contains(textMap[names.ButtonKey], textMap[names.SentenceKey], StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void ANameThatIsEnglishForEveryoneStaysAsItIs(string language)
    {
        Dictionary<string, string> textMap = ReadLanguage(language);

        Assert.All(NAMES_THAT_STAY_ENGLISH, names => Assert.Contains(names.Name, textMap[names.SentenceKey], StringComparison.Ordinal));
        Assert.All(ReadShownTexts(language), static text => Assert.All(
            PRODUCT_NAMES.Where(name => FindEnglishText(text.Key).Contains(name, StringComparison.Ordinal)),
            name => Assert.Contains(name, text.Value, StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheTwelveMonthsHaveTwelveNames(string language)
    {
        string[] months = [.. ReadLanguage(language).Where(static text => text.Key.StartsWith(MONTH_KEY_START, StringComparison.Ordinal)).Select(static text => text.Value)];

        Assert.Equal(12, months.Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheListOfModsDescribesTheModInTheLanguage(string language)
    {
        string description = GameTranslation.ReadDescription(language);
        string finishSetup = LoadTextsOf(language, InstalledGame.ReadFonts(NORMAL_TEXT_SIZE, language)?.Small)["FINISH_SETUP"];

        Assert.Equal([GameTranslation.DESCRIPTION_KEY], GameTranslation.ReadFile(language, GameTranslation.MOD_LIST_FILE_NAME).Keys);
        Assert.Contains("Better Saves", description, StringComparison.Ordinal);
        Assert.DoesNotContain("  ", description, StringComparison.Ordinal);
        Assert.DoesNotContain('<', description);
        // In a game without the missing letters the button on the screen has them, and the list of mods does not.
        if (language != SIMPLIFIED_CHINESE || InstalledGame.FindModOptionsScriptPath() is not null)
        {
            Assert.Contains(finishSetup, description, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheGameReadsTheEntryInItsListOfModsAgain()
    {
        Script script = new();
        script.DoString("""
            readIds = {}
            function getModInfoByID(modId) return { id = modId } end
            Translator = { readModTranslation = function(modInfo) readIds[#readIds + 1] = modInfo.id end }
            """);

        ModTexts.Run(script);

        Assert.Equal(["BetterSaves"], script.Globals.Get("readIds").Table.Values.Select(static id => id.String));
    }

    [Theory]
    [InlineData("AR", "0 respaldos", "1 respaldo", "2 respaldos", "21 respaldos")]
    [InlineData("CA", "0 còpies", "1 còpia", "2 còpies", "21 còpies")]
    [InlineData("CH", "0 個備份", "1 個備份", "2 個備份")]
    [InlineData("CS", "0 záloh", "1 záloha", "2 zálohy", "4 zálohy", "5 záloh", "21 záloh", "22 záloh")]
    [InlineData("DE", "0 Backups", "1 Backup", "2 Backups", "21 Backups")]
    [InlineData("FI", "0 varmuuskopiota", "1 varmuuskopio", "2 varmuuskopiota")]
    [InlineData("FR", "0 copie de secours", "1 copie de secours", "2 copies de secours", "101 copies de secours")]
    [InlineData("HU", "0 másolat", "1 másolat", "2 másolat")]
    [InlineData("JP", "バックアップ0件", "バックアップ1件", "バックアップ2件")]
    [InlineData("PL", "0 kopii", "1 kopia", "2 kopie", "4 kopie", "5 kopii", "12 kopii", "21 kopii", "22 kopie", "112 kopii", "122 kopie")]
    [InlineData("PTBR", "0 backup", "1 backup", "2 backups")]
    [InlineData("RO", "0 copii de rezervă", "1 copie de rezervă", "2 copii de rezervă", "19 copii de rezervă", "20 de copii de rezervă", "101 copii de rezervă", "119 copii de rezervă", "120 de copii de rezervă")]
    [InlineData("RU", "0 бэкапов", "1 бэкап", "2 бэкапа", "4 бэкапа", "5 бэкапов", "11 бэкапов", "12 бэкапов", "14 бэкапов", "21 бэкап", "22 бэкапа", "25 бэкапов", "111 бэкапов", "112 бэкапов", "121 бэкап")]
    [InlineData("TR", "0 yedek", "1 yedek", "2 yedek")]
    [InlineData("UA", "0 копій", "1 копія", "3 копії", "5 копій", "11 копій", "21 копія", "23 копії", "111 копій")]
    public void TheNumberDecidesTheFormOfTheWord(string language, params string[] expectedTexts)
    {
        Table texts = ModTexts.Load(GameTranslation.Read(language));

        Assert.All(expectedTexts, expectedText =>
        {
            int number = int.Parse(string.Concat(expectedText.Where(char.IsAsciiDigit)));

            Assert.Equal(expectedText, texts.OwnerScript.Call(texts.Get("count"), "BACKUPS", number).String);
        });
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void WhatTheHelperSaysIsShownInTheLanguage(string language)
    {
        Table texts = ModTexts.Load(GameTranslation.Read(language));
        Dictionary<string, string> textMap = ModTexts.ReadShownTexts(texts);

        Assert.All(ListHelperTexts(), sentence =>
        {
            string line = sentence.Value.Replace(PLACE_AT_THE_END, WHAT_WINDOWS_SAID, StringComparison.Ordinal);
            string expectedLine = textMap[sentence.Key].Replace(PLACE_AT_THE_END, WHAT_WINDOWS_SAID, StringComparison.Ordinal);

            Assert.Equal(expectedLine, texts.OwnerScript.Call(texts.Get("translateHelperLine"), line).String);
        });
    }

    [Fact]
    public void ASentenceThatOnlyANewerHelperSaysStaysAsItIs()
    {
        const string NEW_SENTENCE = "Better Saves has learned a new sentence.";
        Table texts = ModTexts.Load(GameTranslation.Read("DE"));

        Assert.Equal(NEW_SENTENCE, texts.OwnerScript.Call(texts.Get("translateHelperLine"), NEW_SENTENCE).String);
    }

    [Fact]
    public void TheModKnowsEverySentenceOfTheHelperWordForWord()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ProgramSources", WATCHER_SOURCE_FILE_NAME));
        string[] sentences =
        [
            .. typeof(WatcherService).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                .Where(static field => field.IsLiteral && field.Name.EndsWith(WATCHER_SENTENCE_NAME_END, StringComparison.Ordinal))
                .Select(static field => field.GetRawConstantValue())
                .OfType<string>()
        ];
        string[] knownSentences = [.. ListHelperTexts().Select(static sentence => sentence.Value)];

        Assert.NotEmpty(sentences);
        Assert.All(sentences, sentence => Assert.Contains(sentence, knownSentences));
        Assert.All(knownSentences, sentence => Assert.Contains(
            sentence.EndsWith(PLACE_AT_THE_END, StringComparison.Ordinal) ? $"$\"{sentence[..^PLACE_AT_THE_END.Length]}{{" : $"\"{sentence}\"",
            source,
            StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("function getTextOrNull() return nil end")]
    [InlineData("function getTextOrNull() error('This game reads no translations of mods.') end")]
    public void AGameWithoutTheTranslationsShowsTheModInEnglish(string gameFunction)
    {
        Script script = new();
        script.DoString(gameFunction);

        Assert.Equal(ENGLISH_TEXT_MAP, ModTexts.ReadShownTexts(ModTexts.Run(script)));
    }

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void WithTheGamesOwnFontsEveryLetterIsDrawn(string language)
    {
        string description = GameTranslation.ReadDescription(language);

        foreach (string textSize in TEXT_SIZES)
        {
            GameFonts fonts = InstalledGame.ReadFonts(textSize, language) ?? throw new InvalidOperationException("The game was not found.");
            Dictionary<string, string> shownTextMap = LoadTextsOf(language, fonts.Small);

            Assert.All(shownTextMap.Values.Append(description), text => Assert.All(text, letter =>
            {
                Assert.True(fonts.Small.CharacterWidthMap.ContainsKey(letter), $"At {textSize} the small font has no {letter} for: {text}");
                Assert.True(fonts.Medium.CharacterWidthMap.ContainsKey(letter), $"At {textSize} the medium font has no {letter} for: {text}");
            }));
        }
    }

    [Fact]
    public void ALetterThatTheFontHasIsNeverReplaced()
    {
        Dictionary<string, string> writtenTextMap = ReadLanguage(SIMPLIFIED_CHINESE);
        string letterPairs = writtenTextMap[LETTER_PAIRS_KEY];
        Dictionary<int, int> wholeFontMap = writtenTextMap.Values.SelectMany(static text => text).Distinct().ToDictionary(static letter => (int)letter, static _ => 1);
        Dictionary<int, int> poorFontMap = new(wholeFontMap);
        poorFontMap.Remove(letterPairs[0]);

        Dictionary<string, string> wholeTextMap = LoadTextsOf(SIMPLIFIED_CHINESE, new FontMetrics(1, wholeFontMap));
        Dictionary<string, string> poorTextMap = LoadTextsOf(SIMPLIFIED_CHINESE, new FontMetrics(1, poorFontMap));

        Assert.All(wholeTextMap, text => Assert.Equal(writtenTextMap[text.Key].Replace("%%", "%", StringComparison.Ordinal), text.Value));
        Assert.Contains(wholeTextMap.Values, text => text.Contains(letterPairs[0], StringComparison.Ordinal));
        Assert.All(poorTextMap, text => Assert.Equal(wholeTextMap[text.Key].Replace(letterPairs[0], letterPairs[1]), text.Value));
    }

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void WithTheGamesOwnFontsEveryNameOnTheOptionsPageHasRoom(string language)
    {
        // The page takes 70 % of the window, and a name ends at a third of the page.
        const double NAME_PART_OF_WINDOW = 0.7 / 3;
        string[] optionKeys = ["OPTION_INTERVAL", "OPTION_NEWEST", "OPTION_DAILY", "OPTION_DELETED", "OPTION_SPIFFO", "OPTION_WINDOWS", "OPTION_UPDATE"];

        foreach ((string textSize, int width, _) in InstalledGame.COMMON_SCREENS)
        {
            GameFonts fonts = InstalledGame.ReadFonts(textSize, language) ?? throw new InvalidOperationException("The game was not found.");
            Dictionary<string, string> shownTextMap = LoadTextsOf(language, fonts.Small);

            Assert.All(optionKeys, key => Assert.InRange(fonts.Small.Measure(shownTextMap[key]), 1, width * NAME_PART_OF_WINDOW));
        }
    }

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void WithTheGamesOwnFontsEveryQuestionBreaksIntoLinesThatFit(string language)
    {
        // The CONFIRMATION_WIDTH_IN_LINES of BetterSavesWindow.lua, and what the game's dialog keeps free beside its text.
        const int DIALOG_WIDTH_IN_LINES = 22;
        const int DIALOG_MARGINS = 44;
        string[] questionKeys = [.. ENGLISH_TEXT_MAP.Keys.Where(static key => key.StartsWith("CONFIRM_", StringComparison.Ordinal))];

        foreach (string textSize in TEXT_SIZES)
        {
            GameFonts fonts = InstalledGame.ReadFonts(textSize, language) ?? throw new InvalidOperationException("The game was not found.");
            Dictionary<string, string> shownTextMap = LoadTextsOf(language, fonts.Small);
            double room = fonts.Small.LineHeight * DIALOG_WIDTH_IN_LINES - DIALOG_MARGINS;

            // The game breaks a line only at a space.
            Assert.All(questionKeys.SelectMany(key => shownTextMap[key].Split(' ')), piece => Assert.InRange(fonts.Small.Measure(piece), 0, room));
        }
    }

    [InstalledGameTheory]
    [MemberData(nameof(Languages))]
    public void WithTheGamesOwnFontsNoLineOfTheDescriptionRunsUnderThePicture(string language)
    {
        // The list of mods takes 90 % of the window, half of that is for the chosen mod, and its picture with all margins takes the rest.
        const double ENTRY_PART_OF_WINDOW = 0.9 / 2;
        const int PICTURE_AND_MARGINS = 253;
        string writtenDescription = GameTranslation.ReadFile(language, GameTranslation.MOD_LIST_FILE_NAME)[GameTranslation.DESCRIPTION_KEY];
        string[] pieces = [.. writtenDescription.Split(GameTranslation.LINE_BREAK).SelectMany(static part => part.Split(' '))];

        foreach ((string textSize, int width, _) in InstalledGame.COMMON_SCREENS)
        {
            GameFonts fonts = InstalledGame.ReadFonts(textSize, language) ?? throw new InvalidOperationException("The game was not found.");
            double room = width * ENTRY_PART_OF_WINDOW - PICTURE_AND_MARGINS;

            Assert.All(pieces, piece => Assert.InRange(fonts.Small.Measure(piece), 1, room));
            Assert.Equal(0, fonts.Small.Measure(GameTranslation.LINE_BREAK[..1]));
        }
    }

    private static IEnumerable<string> ListCountedNames() =>
        ENGLISH_TEXT_MAP.Keys.Where(static key => key.EndsWith(ONE_FORM, StringComparison.Ordinal)).Select(static key => key[..^ONE_FORM.Length]);

    private static IEnumerable<KeyValuePair<string, string>> ListHelperTexts() =>
        ENGLISH_TEXT_MAP.Where(static text => text.Key.StartsWith(HELPER_KEY_START, StringComparison.Ordinal));

    /// <summary>
    /// Leaves out the two entries that only tell the script what to do.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> ReadShownTexts(string language) =>
        ReadLanguage(language).Where(static text => text.Key is not (ModTexts.RULE_KEY or LETTER_PAIRS_KEY));

    private static IEnumerable<KeyValuePair<string, string>> ReadTextsWithAnEnd(string language) =>
        ReadShownTexts(language).Where(static text => !Array.Exists(KEY_STARTS_WITHOUT_AN_END, start => text.Key.StartsWith(start, StringComparison.Ordinal)));

    private static Dictionary<string, string> ReadLanguage(string language) => GameTranslation.ReadFile(language, GameTranslation.TEXTS_FILE_NAME)
        .ToDictionary(
            static text => text.Key.StartsWith(GameTranslation.KEY_START, StringComparison.Ordinal)
                ? text.Key[GameTranslation.KEY_START.Length..]
                : throw new InvalidDataException($"The mod never asks for {text.Key}."),
            static text => text.Value);

    private static string FindEnglishText(string key) => key.EndsWith(FEW_FORM, StringComparison.Ordinal)
        ? ENGLISH_TEXT_MAP[key[..^FEW_FORM.Length]]
        : ENGLISH_TEXT_MAP[key];

    private static List<string> ListPlaces(string text)
    {
        List<string> places = [];

        for (int index = 0; index < text.Length - 1; index++)
        {
            if (text[index] == '%' && char.IsAsciiDigit(text[index + 1]))
            {
                places.Add(text.Substring(index, 2));
            }
        }

        places.Sort(StringComparer.Ordinal);
        return places;
    }

    private static string FindEnd(string text) => text switch
    {
        _ when text.EndsWith(DOTS, StringComparison.Ordinal) => DOTS,
        [.., '.' or '。'] => FULL_STOP,
        [.., '?' or '？'] => "?",
        [.., '!' or '！'] => "!",
        _ => string.Empty
    };

    /// <summary>
    /// Leaves out the English form for one, which stays in a language where the number changes nothing.
    /// </summary>
    private static Dictionary<string, string> LoadTextsOf(string language, FontMetrics? smallFont)
    {
        Dictionary<string, string> writtenTextMap = ReadLanguage(language);

        return ModTexts.ReadShownTexts(ModTexts.Load(GameTranslation.Read(language), smallFont))
            .Where(text => writtenTextMap.ContainsKey(text.Key))
            .ToDictionary();
    }
}
