using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace BetterSaves.Tests.GameIntegration;

/// <summary>
/// Every call here must behave as the game's own call of that name does.
/// </summary>
internal sealed class ModScriptHost
{
    public const string MOD_OPTIONS_SECTION_ID = "BetterSaves";

    public const string LIVE_SAVE_RADIO_PART = "radio";
    public const string LIVE_SAVE_FISHING_PART = "fishing";
    public const string LIVE_SAVE_BACKGROUND_PART = "background";
    public const string LIVE_SAVE_VEHICLES_PART = "cars";

    public const string WRITTEN_VEHICLE_PREFIX = "car ";

    public const int VEHICLES_PER_FRAME = 5;

    public const string SAVED_OPTIONS_FILE_NAME = "ModOptions.ini";

    public const string GAME_VERSION = "42.22.2";
    public const string CHARACTER_FORENAME = "Bob";
    public const string CHARACTER_SURNAME = "Smith";
    public const double HOURS_SURVIVED = 12.5;
    public const int ZOMBIE_KILLS = 214;
    public const double FULL_HEALTH = 100;
    public const string GAME_DATE_TEXT = "1993-07-12 14:05";

    public const int SCREEN_WIDTH = 1920;
    public const int SCREEN_HEIGHT = 1080;

    public const int FONT_HEIGHT = 19;

    public const string SPIFFO_PICTURE_PATH = "media/ui/survival_guide_spiffo/spiffo_inventory.png";
    public const string RESTING_SPIFFO_PICTURE_PATH = "media/ui/survival_guide_spiffo/spiffo_food.png";
    public const int SPIFFO_PICTURE_WIDTH = 246;
    public const int SPIFFO_PICTURE_HEIGHT = 350;

    public const int SPIFFO_VISIBLE_LEFT = 10;
    public const int SPIFFO_VISIBLE_TOP = 75;
    public const int SPIFFO_VISIBLE_RIGHT = 239;
    public const int SPIFFO_VISIBLE_BOTTOM = 311;

    private const string SCRIPT_FILE_NAME = "BetterSavesClient.lua";
    private const string SCRIPT_FILE_PATTERN = "BetterSaves*.lua";
    private const string SCRIPT_FILE_EXTENSION = ".lua";
    private const string MOD_TABLE_NAME = "BetterSaves";
    private const string MOD_PROBLEM_PREFIX = "[BetterSaves]";
    private const char SAVE_KEY_SEPARATOR = '/';
    private const string STAND_IN_DIRECTORY_NAME = "GameStandIns";
    private const string SHIPPED_MOD_FILES_DIRECTORY_NAME = "ModFiles";
    private const string MOD_OPTIONS_STAND_IN_FILE_NAME = "ModOptionsStandIn.lua";
    private const string OPTIONS_SCREEN_STAND_IN_FILE_NAME = "OptionsScreenStandIn.lua";
    private const string USER_INTERFACE_STAND_IN_FILE_NAME = "UserInterfaceStandIn.lua";
    private const string USER_INTERFACE_SETTINGS_TABLE_NAME = "TestUiSettings";
    private const string SMALL_FONT_NAME = "Small";
    private const string MEDIUM_FONT_NAME = "Medium";
    private const string OPTIONS_SCREEN_TABLE_NAME = "TestOptionsScreen";
    private const string GAME_START_EVENT = "OnGameStart";
    private const string MAIN_MENU_ENTER_EVENT = "OnMainMenuEnter";
    private const string TICK_EVENT = "OnTickEvenPaused";
    private const string UNPAUSED_TICK_EVENT = "OnTick";
    private const string FRONT_END_TICK_EVENT = "OnFETick";
    private const string POST_SAVE_EVENT = "OnPostSave";
    private const string PLAYER_DEATH_EVENT = "OnPlayerDeath";
    private const string DRAW_EVENT = "OnPostUIDraw";
    private const int GAME_YEAR = 1993;
    private const int GAME_MONTH_FROM_ZERO = 6;
    private const int GAME_DAY_FROM_ZERO = 11;
    private const int GAME_HOUR = 14;
    private const int GAME_MINUTES = 5;
    private const int PAUSED_GAME_SPEED = 0;

    // A game day lasts one real hour, the game's default.
    private const double WORLD_AGE_HOURS_AT_START = 2_982.2;
    private const double GAME_HOURS_PER_REAL_MILLISECOND = 24.0 / 3_600_000;

    private const int PICTURE_SIZE = 256;

    // Where a PNG file holds its width and then its height.
    private const int PNG_WIDTH_OFFSET = 16;
    private const int PNG_HEADER_LENGTH = 24;

    private const int MOODLE_SIZE_SCALES_WITH_TEXT = 7;
    private const int FONT_SIZE_REAL_1X = 2;
    private const int DRAWN_TEXT_ARGUMENT_INDEX = 4;

    // Each count includes the object the call is made on, since the game picks among its calls of one name by
    // the number of arguments.
    private const int DRAW_STRING_ARGUMENT_COUNT = 9;
    private const int DRAWN_TEXT_X_ARGUMENT_INDEX = 2;
    private const int DRAWN_TEXT_Y_ARGUMENT_INDEX = 3;
    private const int DRAWN_TEXT_RED_ARGUMENT_INDEX = 5;

    private const int RENDER_ARGUMENT_COUNT = 15;
    private const int RENDERED_PICTURE_ARGUMENT_INDEX = 1;
    private const int FIRST_CORNER_ARGUMENT_INDEX = 2;
    private const int RENDERED_ALPHA_ARGUMENT_INDEX = 13;

    private const int RENDER_POLY_ARGUMENT_COUNT = 13;
    private const int SHAPE_FIRST_CORNER_ARGUMENT_INDEX = 1;
    private const int SHAPE_RED_ARGUMENT_INDEX = 9;

    private const int CREATE_IF_MISSING_ARGUMENT_INDEX = 1;
    private const int MOD_FILE_NAME_ARGUMENT_INDEX = 1;
    private const string MOD_ID = "BetterSaves";
    private const string GAME_VERSION_DIRECTORY_NAME = "42";
    private const string COMMON_DIRECTORY_NAME = "common";
    private const string MOD_STORAGE_DIRECTORY_NAME = "mod_storage";
    private const string MOD_STORAGE_FUNCTION_NAME = "getModStorage";
    private const int OPTION_VALUE_INDEX = 0;
    private const int CONTROL_VALUE_INDEX = 1;
    private const int SLIDER_LABEL_INDEX = 2;
    private const int SLIDER_MAXIMUM_INDEX = 3;
    private const int SLIDER_MINIMUM_INDEX = 4;

    // In the order in which the game loads the scripts of a folder, by their names.
    private static readonly string[] SCRIPT_FILE_NAMES =
        [.. Directory.EnumerateFiles(AppContext.BaseDirectory, SCRIPT_FILE_PATTERN).Select(static filePath => Path.GetFileName(filePath)).Order(StringComparer.Ordinal)];

    // The parts of a live save besides the systems are the radio, the fish and the game's background save.
    private const int FIXED_LIVE_SAVE_PART_COUNT = 3;

    private static readonly string[] DEFAULT_GLOBAL_OBJECT_SYSTEM_NAMES = ["farming", "traps"];

    private static readonly string[] GAME_EVENT_NAMES =
        [GAME_START_EVENT, MAIN_MENU_ENTER_EVENT, TICK_EVENT, UNPAUSED_TICK_EVENT, FRONT_END_TICK_EVENT, POST_SAVE_EVENT, PLAYER_DEATH_EVENT, DRAW_EVENT];

    private static readonly HashSet<string> WRITABLE_FILE_EXTENSION_SET = new(StringComparer.OrdinalIgnoreCase) { ".ini", ".cfg", ".txt", ".log", ".json" };

    private const FileShare GAME_FILE_SHARE = FileShare.ReadWrite;

    private readonly Script _script = new();
    private readonly Dictionary<string, List<DynValue>> _handlersByEventMap = [];
    private readonly List<string> _printedLines = [];
    private readonly string _luaDirectoryPath;
    private readonly string _modStorageDirectoryPath;
    private readonly Table _modStorage;
    // The game runs every Lua handler on its one main thread, so the host never runs two at once either.
    private readonly Lock _scriptLock = new();
    private readonly List<string> _savedLiveSaveParts = [];
    private readonly HashSet<string> _loadedScriptFileNames = [];
    private readonly Table? _optionsScreen;
    private readonly Table _mainScreen;
    private readonly GameTranslation? _translation;

    private long _worldClockUnixMilliseconds;
    private bool _isPausedByMenu;

    public ModScriptHost(
        string luaDirectoryPath,
        Func<long> clock,
        ModOptionsPage optionsPage = ModOptionsPage.StandIn,
        string? gameModOptionsScriptPath = null,
        bool hasUserInterface = false,
        UserInterfaceScreen? screen = null,
        bool hasModStorage = false,
        GameTranslation? translation = null)
    {
        _luaDirectoryPath = luaDirectoryPath;
        _translation = translation;

        _modStorageDirectoryPath = Path.Combine(Path.GetDirectoryName(luaDirectoryPath) ?? luaDirectoryPath, MOD_STORAGE_DIRECTORY_NAME, MOD_ID.ToLowerInvariant());
        _modStorage = CreateModStorage();
        HasModStorage = hasModStorage;
        Clock = clock;
        ScreenWidth = screen?.Width ?? SCREEN_WIDTH;
        ScreenHeight = screen?.Height ?? SCREEN_HEIGHT;
        Directory.CreateDirectory(luaDirectoryPath);

        _script.Options.DebugPrint = _printedLines.Add;

        _mainScreen = CreateMainScreen();
        RegisterGameFunctions();

        string? modOptionsScriptPath = optionsPage switch
        {
            ModOptionsPage.None => null,
            ModOptionsPage.StandIn => Path.Combine(AppContext.BaseDirectory, STAND_IN_DIRECTORY_NAME, MOD_OPTIONS_STAND_IN_FILE_NAME),
            ModOptionsPage.GameScript => gameModOptionsScriptPath ?? throw new ArgumentNullException(nameof(gameModOptionsScriptPath)),
            _ => throw new ArgumentOutOfRangeException(nameof(optionsPage), $"Not expected: {optionsPage}")
        };

        if (modOptionsScriptPath is not null)
        {
            // The game loads its own scripts before the scripts of mods.
            RunScriptFile(modOptionsScriptPath);
            RunScriptFile(Path.Combine(AppContext.BaseDirectory, STAND_IN_DIRECTORY_NAME, OPTIONS_SCREEN_STAND_IN_FILE_NAME));
            _optionsScreen = _script.Globals.Get(OPTIONS_SCREEN_TABLE_NAME).Table;
        }

        if (hasUserInterface)
        {
            _script.Globals[USER_INTERFACE_SETTINGS_TABLE_NAME] = CreateUserInterfaceSettings(screen);
            RunScriptFile(Path.Combine(AppContext.BaseDirectory, STAND_IN_DIRECTORY_NAME, USER_INTERFACE_STAND_IN_FILE_NAME));
        }

        foreach (string scriptFileName in hasUserInterface ? SCRIPT_FILE_NAMES : [SCRIPT_FILE_NAME])
        {
            LoadModScript(scriptFileName);
        }
    }

    /// <summary>
    /// The mod catches the failure of an extra, so a test sees it only here.
    /// </summary>
    public List<string> ReportedProblems
    {
        get
        {
            lock (_scriptLock)
            {
                return _printedLines.FindAll(static line => line.Contains(MOD_PROBLEM_PREFIX, StringComparison.Ordinal));
            }
        }
    }

    public Func<long> Clock { get; set; }

    public TimeSpan LocalTimeOffset { get; set; }

    public int ScreenWidth { get; }

    public int ScreenHeight { get; }

    public string GameMode { get; set; } = TestWorkspace.GAME_MODE;

    public string SaveName { get; set; } = TestWorkspace.SAVE_NAME;

    public bool HasPlayer { get; set; } = true;

    public string CharacterForename { get; set; } = CHARACTER_FORENAME;

    public string CharacterSurname { get; set; } = CHARACTER_SURNAME;

    public double HoursSurvived { get; set; } = HOURS_SURVIVED;

    public int ZombieKills { get; set; } = ZOMBIE_KILLS;

    public double Health { get; set; } = FULL_HEALTH;

    public bool HasInjury { get; set; }

    public bool IsInfected { get; set; }

    public int BittenPartCount { get; set; }

    public bool IsPlayerDead { get; set; }

    public bool IsPlayerAsleep { get; set; }

    public bool IsPausedByKey { get; set; }

    // Opening the menu pauses the game, and a script can end that pause while the menu stays open.
    public bool IsPauseMenuOpen
    {
        get;
        set
        {
            field = value;
            _isPausedByMenu = value;
        }
    }

    public bool IsWorldMapOpen { get; set; }

    public double WorldAgeHours { get; set; } = WORLD_AGE_HOURS_AT_START;

    public IReadOnlyList<string> GlobalObjectSystemNames { get; set; } = DEFAULT_GLOBAL_OBJECT_SYSTEM_NAMES;

    public string? FailingLiveSavePart { get; set; }

    public Action<string>? OnLiveSavePart { get; set; }

    public IReadOnlyList<int> LoadedVehicleIds { get; set; } = [];

    public HashSet<int> VehicleIdsRemovedFromWorld { get; } = [];

    public bool IsVehicleListBroken { get; set; }

    public IReadOnlyList<string> SavedLiveSaveParts
    {
        get
        {
            lock (_scriptLock)
            {
                return [.. _savedLiveSaveParts];
            }
        }
    }

    public int LiveSaveFrameCount =>
        GlobalObjectSystemNames.Count + FIXED_LIVE_SAVE_PART_COUNT + (ListVehicleIdsInWorld().Count + VEHICLES_PER_FRAME - 1) / VEHICLES_PER_FRAME;

    public bool IsMultiplayerClient { get; set; }

    public Action? OnSaveGame { get; set; }

    public int SaveGameCallCount { get; private set; }

    public int ExitToMenuCallCount { get; private set; }

    public bool IsMainMenuIdle { get; set; } = true;

    public string? ModDirectoryPath { get; set; }

    public List<string> LoadedSaves { get; } = [];

    public Action<string>? OnDeleteSave { get; set; }

    public List<string> LoadedPicturePaths { get; } = [];

    public string? LastDrawnText { get; private set; }

    public List<DrawnText> DrawnTexts { get; } = [];

    public List<DrawnPicture> DrawnPictures { get; } = [];

    public List<DrawnShape> DrawnShapes { get; } = [];

    public int DrawnShapeCount => DrawnShapes.Count;

    public bool HasSpiffoPicture { get; set; } = true;

    public int MoodleSizeOption { get; set; } = MOODLE_SIZE_SCALES_WITH_TEXT;

    public int FontSizeReal { get; set; } = FONT_SIZE_REAL_1X;

    public bool HasMoodleOptions { get; set; } = true;

    public bool HasModStorage { get; }

    public bool HasOptionsSection => _optionsScreen is not null && CallOptionsScreen("hasSection", DynValue.NewString(MOD_OPTIONS_SECTION_ID)).Boolean;

    // The world map pauses the game too, as the pause key and the pause menu do.
    public bool IsPaused => IsPausedByKey || _isPausedByMenu || IsWorldMapOpen;

    public void StartGame()
    {
        _mainScreen.Get("instance").Table.Set("inGame", DynValue.True);
        _worldClockUnixMilliseconds = Clock();
        Raise(GAME_START_EVENT);
    }

    public string? GetLoadedSave() => CallMod("getLoadedSave") is { Type: DataType.String } saveKey ? saveKey.String : null;

    public List<ModBackupRow> GetBackups(string saveKey)
    {
        Table rows = CallMod("getBackups", DynValue.NewString(saveKey)).Table;
        List<ModBackupRow> backups = new(rows.Length);

        for (int rowNumber = 1; rowNumber <= rows.Length; rowNumber++)
        {
            Table row = rows.Get(rowNumber).Table;

            backups.Add(new ModBackupRow(
                row.Get("save").String,
                row.Get("file").String,
                (long)row.Get("unixMs").Number,
                row.Get("timeText").String,
                row.Get("why").String,
                row.Get("completeness").String,
                (long)row.Get("sizeBytes").Number,
                row.Get("gameDateText").String,
                row.Get("characterName").String,
                row.Get("playerState").String,
                row.Get("facts") is { Type: DataType.Table } facts
                    ? new ModCharacterFacts((int)facts.Table.Get("hoursSurvived").Number, (int)facts.Table.Get("kills").Number, facts.Table.Get("condition").String)
                    : null,
                CallMod("findTrouble", DynValue.NewTable(row)) is { Type: DataType.String } trouble ? trouble.String : null));
        }

        return backups;
    }

    public List<string> GetSavesWithBackups()
    {
        Table saves = CallMod("getSaves").Table;
        List<string> saveKeys = new(saves.Length);

        for (int saveNumber = 1; saveNumber <= saves.Length; saveNumber++)
        {
            saveKeys.Add(saves.Get(saveNumber).Table.Get("key").String);
        }

        return saveKeys;
    }

    public string? FindBackupFileToGoBackTo(string saveKey) =>
        CallMod("findBackupToGoBackTo", DynValue.NewString(saveKey)) is { Type: DataType.Table } backup ? backup.Table.Get("file").String : null;

    public string DescribeAge(long unixMilliseconds) => CallMod("describeAge", DynValue.NewNumber(unixMilliseconds)).String;

    public string GetHealth()
    {
        DynValue health = CallMod("getHealth");

        return (health.Type == DataType.Tuple ? health.Tuple[0] : health).String;
    }

    public string? GetReadyHelperVersion() => CallMod("getReadyHelperVersion") switch
    {
        { Type: DataType.String } version => version.String,
        { Type: DataType.Nil or DataType.Void } => null,
        DynValue answer => throw new InvalidDataException($"Not expected: the mod answered with a value of type {answer.Type}.")
    };

    public string GetHelperUpdateState() => CallMod("getHelperUpdate").Tuple[0].String;

    public bool IsBusy() => CallMod("isBusy").Boolean;

    public ModActivity? GetActivity() => CallMod("getActivity") is { Type: DataType.Table } activity
        ? new ModActivity(
            activity.Table.Get("kind").String,
            activity.Table.Get("stage").String,
            activity.Table.Get("text").String,
            activity.Table.Get("isWarning").Boolean,
            activity.Table.Get("progressPercent") is { Type: DataType.Number } percent ? (int)percent.Number : null)
        : null;

    public ModCommandOutcome BackUpNow() => ToOutcome(CallMod("backUpNow"));

    public ModCommandOutcome Restore(string saveKey, string backupFileName) =>
        ToOutcome(CallMod("restore", DynValue.NewString(saveKey), DynValue.NewString(backupFileName)));

    public bool CanOpenBackupFolder() => CallMod("canOpenBackupFolder").Boolean;

    public ModCommandOutcome OpenBackupFolder(string saveKey, string backupFileName) =>
        ToOutcome(CallMod("openBackupFolder", DynValue.NewString(saveKey), DynValue.NewString(backupFileName)));

    public ModCommandOutcome DeleteBackups(string saveKey) => ToOutcome(CallMod("deleteBackups", DynValue.NewString(saveKey)));

    public void NoteDeletedSave(string saveKey) => CallMod("noteDeletedSave", DynValue.NewString(saveKey));

    public void Tick()
    {
        long nowUnixMilliseconds = Clock();

        if (!IsPaused && nowUnixMilliseconds > _worldClockUnixMilliseconds)
        {
            WorldAgeHours += (nowUnixMilliseconds - _worldClockUnixMilliseconds) * GAME_HOURS_PER_REAL_MILLISECOND;
        }

        _worldClockUnixMilliseconds = nowUnixMilliseconds;
        if (!IsPaused)
        {
            Raise(UNPAUSED_TICK_EVENT);
        }
        Raise(TICK_EVENT);
    }

    public void FrontEndTick() => Raise(FRONT_END_TICK_EVENT);

    public void BuildOptionsScreen() => CallOptionsScreen("build");

    public void OpenOptionsScreen() => CallOptionsScreen("show");

    public void MoveSlider(string settingKey, double value) =>
        CallOptionsScreen("move", DynValue.NewString(MOD_OPTIONS_SECTION_ID), DynValue.NewString(settingKey), DynValue.NewNumber(value));

    public void SetTickBox(string settingKey, bool isTicked) =>
        CallOptionsScreen("move", DynValue.NewString(MOD_OPTIONS_SECTION_ID), DynValue.NewString(settingKey), DynValue.NewBoolean(isTicked));

    public void PressApply() => CallOptionsScreen("apply");

    public void BreakOptionsPage() => CallOptionsScreen("breakOptions", DynValue.NewString(MOD_OPTIONS_SECTION_ID));

    public SliderReading ReadSlider(string settingKey)
    {
        DynValue[] values = ReadOption(settingKey);

        return new SliderReading(
            values[OPTION_VALUE_INDEX].Number,
            values[CONTROL_VALUE_INDEX].IsNil() ? null : values[CONTROL_VALUE_INDEX].Number,
            values[SLIDER_LABEL_INDEX].IsNil() ? null : values[SLIDER_LABEL_INDEX].String,
            values[SLIDER_MAXIMUM_INDEX].IsNil() ? null : values[SLIDER_MAXIMUM_INDEX].Number);
    }

    public (double? Minimum, double? Maximum) ReadSliderRange(string settingKey)
    {
        DynValue[] values = ReadOption(settingKey);

        return (
            values[SLIDER_MINIMUM_INDEX].IsNil() ? null : values[SLIDER_MINIMUM_INDEX].Number,
            values[SLIDER_MAXIMUM_INDEX].IsNil() ? null : values[SLIDER_MAXIMUM_INDEX].Number);
    }

    public TickBoxReading ReadTickBox(string settingKey)
    {
        DynValue[] values = ReadOption(settingKey);

        return new TickBoxReading(values[OPTION_VALUE_INDEX].Boolean, values[CONTROL_VALUE_INDEX].IsNil() ? null : values[CONTROL_VALUE_INDEX].Boolean);
    }

    public void RaisePostSave() => Raise(POST_SAVE_EVENT);

    public void RaisePlayerDeath() => Raise(PLAYER_DEATH_EVENT, CreatePlayer());

    public void EnterMainMenu() => Raise(MAIN_MENU_ENTER_EVENT);

    public DynValue Evaluate(string luaCode)
    {
        lock (_scriptLock)
        {
            return _script.DoString(luaCode);
        }
    }

    public string? Draw()
    {
        LastDrawnText = null;
        DrawnTexts.Clear();
        DrawnPictures.Clear();
        DrawnShapes.Clear();
        Raise(DRAW_EVENT);
        return LastDrawnText;
    }

    private DynValue[] ReadOption(string settingKey)
    {
        DynValue result = CallOptionsScreen("read", DynValue.NewString(MOD_OPTIONS_SECTION_ID), DynValue.NewString(settingKey));
        DynValue[] values = new DynValue[SLIDER_MINIMUM_INDEX + 1];

        for (int index = 0; index < values.Length; index++)
        {
            values[index] = result.Type == DataType.Tuple
                ? (index < result.Tuple.Length ? result.Tuple[index] : DynValue.Nil)
                : (index == 0 ? result : DynValue.Nil);
        }

        return values;
    }

    private static ModCommandOutcome ToOutcome(DynValue result) => result.Type == DataType.Tuple
        ? new ModCommandOutcome(result.Tuple[0].CastToBool(), result.Tuple.Length > 1 && result.Tuple[1].Type == DataType.String ? result.Tuple[1].String : null)
        : new ModCommandOutcome(result.CastToBool(), null);

    private DynValue CallMod(string functionName, params DynValue[] arguments)
    {
        lock (_scriptLock)
        {
            return _script.Call(_script.Globals.Get(MOD_TABLE_NAME).Table.Get(functionName), arguments);
        }
    }

    private DynValue CallOptionsScreen(string functionName, params DynValue[] arguments)
    {
        if (_optionsScreen is null)
        {
            throw new InvalidOperationException("This game has no options page for mods.");
        }

        lock (_scriptLock)
        {
            return _script.Call(_optionsScreen.Get(functionName), arguments);
        }
    }

    private void LoadModScript(string scriptFileName)
    {
        // The game loads a script once, whether a folder or another script brings it first.
        if (_loadedScriptFileNames.Add(scriptFileName))
        {
            RunScriptFile(Path.Combine(AppContext.BaseDirectory, scriptFileName));
        }
    }

    private void RunScriptFile(string scriptFilePath) =>
        _script.DoString(File.ReadAllText(scriptFilePath), codeFriendlyName: Path.GetFileName(scriptFilePath));

    private void Raise(string eventName, params DynValue[] arguments)
    {
        lock (_scriptLock)
        {
            if (!_handlersByEventMap.TryGetValue(eventName, out List<DynValue>? handlers))
            {
                return;
            }

            foreach (DynValue handler in handlers)
            {
                _script.Call(handler, arguments);
            }
        }
    }

    private void RegisterGameFunctions()
    {
        Table globals = _script.Globals;
        Table events = new(_script);

        foreach (string eventName in GAME_EVENT_NAMES)
        {
            Table gameEvent = new(_script);
            gameEvent.Set("Add", DynValue.NewCallback((_, arguments) =>
            {
                if (!_handlersByEventMap.TryGetValue(eventName, out List<DynValue>? handlers))
                {
                    handlers = [];
                    _handlersByEventMap[eventName] = handlers;
                }

                handlers.Add(arguments[0]);
                return DynValue.Nil;
            }));
            events.Set(eventName, DynValue.NewTable(gameEvent));
        }

        globals.Set("Events", DynValue.NewTable(events));

        globals.Set("require", DynValue.NewCallback((_, arguments) =>
        {
            LoadModScript(Path.GetFileName(arguments[0].String) + SCRIPT_FILE_EXTENSION);
            return DynValue.Nil;
        }));
        globals.Set("getTimestampMs", DynValue.NewCallback((_, _) => DynValue.NewNumber(Clock())));
        globals.Set("isClient", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsMultiplayerClient)));
        globals.Set("isServer", DynValue.NewCallback((_, _) => DynValue.False));
        globals.Set("getFileReader", DynValue.NewCallback((_, arguments) => OpenReader(arguments[0].String, arguments[CREATE_IF_MISSING_ARGUMENT_INDEX].CastToBool())));
        globals.Set("getModFileReader", DynValue.NewCallback((_, arguments) => OpenModFileReader(arguments[0].String, arguments[MOD_FILE_NAME_ARGUMENT_INDEX].String)));
        globals.Set("getText", DynValue.NewCallback((_, arguments) => arguments[0]));
        globals.Set("getTextOrNull", DynValue.NewCallback((_, arguments) => ModTexts.FindTranslation(_translation, arguments)));
        globals.Set("luautils", DynValue.NewTable(CreateLuaUtilities()));
        globals.Set("getFileWriter", DynValue.NewCallback((_, arguments) => OpenWriter(arguments[0].String)));

        Table gameFiles = new(_script);
        gameFiles.Set("MOD_OPTIONS", DynValue.NewTable(CreateGameFile(SAVED_OPTIONS_FILE_NAME)));
        globals.Set("GameFile", DynValue.NewTable(gameFiles));
        globals.Set("iter", globals.Get("ipairs"));

        if (HasModStorage)
        {
            globals.Set(MOD_STORAGE_FUNCTION_NAME, DynValue.NewCallback((_, _) => DynValue.NewTable(_modStorage)));
        }
        globals.Set("getWorld", DynValue.NewCallback((_, _) => CreateWorld()));
        globals.Set("getCore", DynValue.NewCallback((_, _) => CreateCore()));
        globals.Set("Locale", DynValue.NewTable(new Table(_script)));
        globals.Set("Calendar", DynValue.NewTable(CreateCalendarClass()));
        globals.Set("SimpleDateFormat", DynValue.NewTable(CreateDateFormatClass()));
        globals.Set("getGameTime", DynValue.NewCallback((_, _) => CreateGameTime()));
        globals.Set("getPlayer", DynValue.NewCallback((_, _) => HasPlayer ? CreatePlayer() : DynValue.Nil));
        globals.Set("getCell", DynValue.NewCallback((_, _) => CreateCell()));
        globals.Set("getTextManager", DynValue.NewCallback((_, _) => CreateTextManager()));
        globals.Set("saveGame", DynValue.NewCallback((_, _) =>
        {
            SaveGameCallCount++;
            OnSaveGame?.Invoke();
            return DynValue.Nil;
        }));

        globals.Set("deleteSave", DynValue.NewCallback((_, arguments) =>
        {
            OnDeleteSave?.Invoke(arguments[0].String);
            return DynValue.Nil;
        }));

        globals.Set("SGlobalObjects", DynValue.NewTable(CreateGlobalObjects()));
        globals.Set("ZomboidRadio", DynValue.NewTable(CreateSavingSingleton("Save", LIVE_SAVE_RADIO_PART)));
        globals.Set("FishSchoolManager", DynValue.NewTable(CreateSavingSingleton("save", LIVE_SAVE_FISHING_PART)));

        globals.Set("getMyDocumentFolder", DynValue.NewCallback((_, _) => DynValue.NewString(Path.GetDirectoryName(_luaDirectoryPath) ?? _luaDirectoryPath)));
        globals.Set("fileExists", DynValue.NewCallback((_, arguments) => DynValue.NewBoolean(File.Exists(arguments[0].String))));
        globals.Set("getTexture", DynValue.NewCallback((_, arguments) => LoadTexture(arguments[0].String)));

        Table renderer = CreateRenderer();
        globals.Set("getRenderer", DynValue.NewCallback((_, _) => DynValue.NewTable(renderer)));

        globals.Set("setGameSpeed", DynValue.NewCallback((_, arguments) =>
        {
            if (arguments[0].Number > PAUSED_GAME_SPEED)
            {
                IsPausedByKey = false;
                _isPausedByMenu = false;
            }

            return DynValue.Nil;
        }));
        globals.Set("pauseSoundAndMusic", DynValue.NewCallback((_, _) => DynValue.Nil));
        globals.Set("setShowPausedMessage", DynValue.NewCallback((_, _) => DynValue.Nil));
        globals.Set("MainScreen", DynValue.NewTable(_mainScreen));

        globals.Set("isGamePaused", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsPaused)));
        Table worldMap = new(_script);
        worldMap.Set("isVisible", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsWorldMapOpen)));
        globals.Set("ISWorldMap_instance", DynValue.NewTable(worldMap));

        Table fonts = new(_script);
        fonts.Set("Small", DynValue.NewString("Small"));
        fonts.Set("Medium", DynValue.NewString("Medium"));
        globals.Set("UIFont", DynValue.NewTable(fonts));
    }

    private DynValue LoadTexture(string picturePath)
    {
        if (picturePath is SPIFFO_PICTURE_PATH or RESTING_SPIFFO_PICTURE_PATH)
        {
            return HasSpiffoPicture ? CreatePicture(picturePath, SPIFFO_PICTURE_WIDTH, SPIFFO_PICTURE_HEIGHT) : DynValue.Nil;
        }

        if (File.Exists(picturePath))
        {
            LoadedPicturePaths.Add(picturePath);
            return CreatePicture(picturePath, PICTURE_SIZE, PICTURE_SIZE);
        }

        string shippedPicturePath = Path.Combine(AppContext.BaseDirectory, SHIPPED_MOD_FILES_DIRECTORY_NAME, GAME_VERSION_DIRECTORY_NAME, picturePath);
        if (!File.Exists(shippedPicturePath))
        {
            return DynValue.Nil;
        }

        (int width, int height) = ReadPictureSize(shippedPicturePath);
        return CreatePicture(picturePath, width, height);
    }

    private static (int Width, int Height) ReadPictureSize(string picturePath)
    {
        Span<byte> header = stackalloc byte[PNG_HEADER_LENGTH];
        using FileStream picture = File.OpenRead(picturePath);
        picture.ReadExactly(header);
        return (BinaryPrimitives.ReadInt32BigEndian(header[PNG_WIDTH_OFFSET..]), BinaryPrimitives.ReadInt32BigEndian(header[(PNG_WIDTH_OFFSET + sizeof(int))..]));
    }

    private Table CreateCalendarClass()
    {
        Table calendarClass = new(_script);
        calendarClass.Set("getInstance", DynValue.NewCallback((_, _) =>
        {
            double unixMilliseconds = Clock();
            Table calendar = new(_script);
            calendar.Set("setTimeInMillis", DynValue.NewCallback((_, arguments) =>
            {
                unixMilliseconds = arguments[1].Number;
                return DynValue.Nil;
            }));
            calendar.Set("getTime", DynValue.NewCallback((_, _) => DynValue.NewNumber(unixMilliseconds)));
            return DynValue.NewTable(calendar);
        }));
        return calendarClass;
    }

    private Table CreateDateFormatClass()
    {
        Table dateFormatClass = new(_script);
        dateFormatClass.Set("new", DynValue.NewCallback((_, formatArguments) =>
        {
            string pattern = formatArguments[0].String;
            Table dateFormat = new(_script);
            dateFormat.Set("format", DynValue.NewCallback((_, arguments) =>
            {
                DateTimeOffset localTime = DateTimeOffset.FromUnixTimeMilliseconds((long)arguments[1].Number).ToOffset(LocalTimeOffset);
                return DynValue.NewString(localTime.ToString(pattern, CultureInfo.InvariantCulture));
            }));
            return DynValue.NewTable(dateFormat);
        }));
        return dateFormatClass;
    }

    private DynValue CreatePicture(string picturePath, int width, int height)
    {
        Table texture = new(_script);
        texture.Set("path", DynValue.NewString(picturePath));
        texture.Set("getWidth", DynValue.NewCallback((_, _) => DynValue.NewNumber(width)));
        texture.Set("getHeight", DynValue.NewCallback((_, _) => DynValue.NewNumber(height)));
        return DynValue.NewTable(texture);
    }

    private Table CreateRenderer()
    {
        Table renderer = new(_script);
        renderer.Set("render", DynValue.NewCallback((_, arguments) =>
        {
            RequireArgumentCount(arguments, RENDER_ARGUMENT_COUNT, "render");
            DrawnPictures.Add(new DrawnPicture(
                arguments[RENDERED_PICTURE_ARGUMENT_INDEX].Table.Get("path").String,
                ReadScreenPoint(arguments, FIRST_CORNER_ARGUMENT_INDEX),
                ReadScreenPoint(arguments, FIRST_CORNER_ARGUMENT_INDEX + 2),
                ReadScreenPoint(arguments, FIRST_CORNER_ARGUMENT_INDEX + 4),
                ReadScreenPoint(arguments, FIRST_CORNER_ARGUMENT_INDEX + 6),
                arguments[RENDERED_ALPHA_ARGUMENT_INDEX].Number));
            return DynValue.Nil;
        }));
        renderer.Set("renderPoly", DynValue.NewCallback((_, arguments) =>
        {
            RequireArgumentCount(arguments, RENDER_POLY_ARGUMENT_COUNT, "renderPoly");
            DrawnShapes.Add(new DrawnShape(
                ReadScreenPoint(arguments, SHAPE_FIRST_CORNER_ARGUMENT_INDEX),
                ReadScreenPoint(arguments, SHAPE_FIRST_CORNER_ARGUMENT_INDEX + 2),
                ReadScreenPoint(arguments, SHAPE_FIRST_CORNER_ARGUMENT_INDEX + 4),
                ReadScreenPoint(arguments, SHAPE_FIRST_CORNER_ARGUMENT_INDEX + 6),
                ReadColor(arguments, SHAPE_RED_ARGUMENT_INDEX)));
            return DynValue.Nil;
        }));
        return renderer;
    }

    private static ScreenPoint ReadScreenPoint(CallbackArguments arguments, int xArgumentIndex) =>
        new(arguments[xArgumentIndex].Number, arguments[xArgumentIndex + 1].Number);

    private static DrawnColor ReadColor(CallbackArguments arguments, int redArgumentIndex) => new(
        arguments[redArgumentIndex].Number,
        arguments[redArgumentIndex + 1].Number,
        arguments[redArgumentIndex + 2].Number,
        arguments[redArgumentIndex + 3].Number);

    private static void RequireArgumentCount(CallbackArguments arguments, int argumentCount, string callName)
    {
        if (arguments.Count != argumentCount)
        {
            throw new ScriptRuntimeException($"The game has no {callName} that takes {arguments.Count - 1} arguments.");
        }
    }

    private Table CreateLuaUtilities()
    {
        Table utilities = new(_script);

        // As in the game's own split, the separator is a set of characters and empty fields are left out.
        utilities.Set("split", DynValue.NewCallback((_, arguments) =>
        {
            Table fields = new(_script);

            foreach (string field in arguments[0].String.Split(arguments[1].String.ToCharArray(), StringSplitOptions.RemoveEmptyEntries))
            {
                fields.Append(DynValue.NewString(field));
            }

            return DynValue.NewTable(fields);
        }));

        return utilities;
    }

    private DynValue OpenModFileReader(string modId, string fileName)
    {
        bool isPathInsideMod = fileName.Length > 0 && !Path.IsPathRooted(fileName) && !fileName.Contains("..", StringComparison.Ordinal);

        if (ModDirectoryPath is null || modId != MOD_ID || !isPathInsideMod)
        {
            return DynValue.Nil;
        }

        string versionFilePath = Path.Combine(ModDirectoryPath, GAME_VERSION_DIRECTORY_NAME, fileName);
        string filePath = File.Exists(versionFilePath) ? versionFilePath : Path.Combine(ModDirectoryPath, COMMON_DIRECTORY_NAME, fileName);

        return File.Exists(filePath) ? ReadLines(filePath) : DynValue.Nil;
    }

    private DynValue OpenReader(string fileName, bool isCreatedWhenMissing)
    {
        string filePath = Path.Combine(_luaDirectoryPath, fileName);

        if (!File.Exists(filePath))
        {
            if (!isCreatedWhenMissing)
            {
                return DynValue.Nil;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? _luaDirectoryPath);
            File.WriteAllBytes(filePath, []);
        }

        return ReadLines(filePath);
    }

    private DynValue ReadLines(string filePath)
    {
        Queue<string> lines = new(ReadFileLines(filePath));

        Table reader = new(_script);
        reader.Set("readLine", DynValue.NewCallback((_, _) => lines.TryDequeue(out string? nextLine) ? DynValue.NewString(nextLine) : DynValue.Nil));
        reader.Set("close", DynValue.NewCallback((_, _) => DynValue.Nil));
        return DynValue.NewTable(reader);
    }

    private static List<string> ReadFileLines(string filePath)
    {
        using FileStream file = new(filePath, FileMode.Open, FileAccess.Read, GAME_FILE_SHARE);
        using StreamReader fileReader = new(file, Encoding.UTF8);
        List<string> lines = [];

        while (fileReader.ReadLine() is string line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private Table CreateModStorage()
    {
        Table storage = new(_script);
        storage.Set("writer", DynValue.NewCallback((_, arguments) => CreateWriter(Path.Combine(_modStorageDirectoryPath, ValidStorageFileName(arguments[1].String)))));
        storage.Set("reader", DynValue.NewCallback((_, arguments) =>
        {
            string fileName = ValidStorageFileName(arguments[1].String);
            string storageFilePath = Path.Combine(_modStorageDirectoryPath, fileName);
            string luaFilePath = Path.Combine(_luaDirectoryPath, fileName);

            if (File.Exists(storageFilePath))
            {
                return ReadLines(storageFilePath);
            }

            return File.Exists(luaFilePath) ? ReadLines(luaFilePath) : DynValue.Nil;
        }));
        return storage;
    }

    private static string ValidStorageFileName(string fileName) =>
        fileName.Length > 0 && !Path.IsPathRooted(fileName) && !fileName.Contains("..", StringComparison.Ordinal)
            ? fileName
            : throw new ScriptRuntimeException($"Invalid storage file name: {fileName}");

    private Table CreateGameFile(string fileName)
    {
        string filePath = Path.Combine(_luaDirectoryPath, fileName);
        Table gameFile = new(_script);
        gameFile.Set("writer", DynValue.NewCallback((_, _) => CreateWriter(filePath)));
        gameFile.Set("exists", DynValue.NewCallback((_, _) => DynValue.NewBoolean(File.Exists(filePath))));
        gameFile.Set("lines", DynValue.NewCallback((_, _) =>
        {
            Table lines = new(_script);

            if (File.Exists(filePath))
            {
                foreach (string line in ReadFileLines(filePath))
                {
                    lines.Append(DynValue.NewString(line));
                }
            }

            return DynValue.NewTable(lines);
        }));
        return gameFile;
    }

    private DynValue OpenWriter(string fileName) =>
        WRITABLE_FILE_EXTENSION_SET.Contains(Path.GetExtension(fileName)) ? CreateWriter(Path.Combine(_luaDirectoryPath, fileName)) : DynValue.Nil;

    private DynValue CreateWriter(string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? _luaDirectoryPath);

        StringBuilder content = new();
        Table writer = new(_script);
        writer.Set("write", DynValue.NewCallback((_, arguments) =>
        {
            content.Append(arguments[1].String);
            return DynValue.Nil;
        }));
        writer.Set("close", DynValue.NewCallback((_, _) =>
        {
            using FileStream file = new(filePath, FileMode.Create, FileAccess.Write, GAME_FILE_SHARE);
            file.Write(Encoding.UTF8.GetBytes(content.ToString()));
            return DynValue.Nil;
        }));
        return DynValue.NewTable(writer);
    }

    private DynValue CreateWorld()
    {
        Table gameMode = new(_script);
        gameMode.Set("toString", DynValue.NewCallback((_, _) => DynValue.NewString(GameMode)));

        Table world = new(_script);
        world.Set("getGameMode", DynValue.NewCallback((_, _) => DynValue.NewTable(gameMode)));
        world.Set("getWorld", DynValue.NewCallback((_, _) => DynValue.NewString(SaveName)));
        return DynValue.NewTable(world);
    }

    private Table CreateMainScreen()
    {
        Table bottomPanel = new(_script);
        bottomPanel.Set("isVisible", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsMainMenuIdle)));

        Table instance = new(_script);
        instance.Set("inGame", DynValue.False);
        instance.Set("bottomPanel", DynValue.NewTable(bottomPanel));
        instance.Set("isVisible", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsPauseMenuOpen || !instance.Get("inGame").CastToBool())));

        Table mainScreen = new(_script);
        mainScreen.Set("instance", DynValue.NewTable(instance));
        mainScreen.Set("continueLatestSave", DynValue.NewCallback((_, arguments) =>
        {
            IsMainMenuIdle = false;
            LoadedSaves.Add($"{arguments[0].String}{SAVE_KEY_SEPARATOR}{arguments[1].String}");
            return DynValue.Nil;
        }));

        return mainScreen;
    }

    private DynValue CreateCore()
    {
        Table core = new(_script);
        core.Set("exitToMenu", DynValue.NewCallback((_, _) =>
        {
            ExitToMenuCallCount++;
            return DynValue.Nil;
        }));
        core.Set("getVersion", DynValue.NewCallback((_, _) => DynValue.NewString(GAME_VERSION)));
        core.Set("getScreenWidth", DynValue.NewCallback((_, _) => DynValue.NewNumber(ScreenWidth)));
        core.Set("getScreenHeight", DynValue.NewCallback((_, _) => DynValue.NewNumber(ScreenHeight)));
        if (HasMoodleOptions)
        {
            core.Set("getOptionMoodleSize", DynValue.NewCallback((_, _) => DynValue.NewNumber(MoodleSizeOption)));
            core.Set("getOptionFontSizeReal", DynValue.NewCallback((_, _) => DynValue.NewNumber(FontSizeReal)));
        }

        return DynValue.NewTable(core);
    }

    private DynValue CreateUserInterfaceSettings(UserInterfaceScreen? screen)
    {
        if (screen is null)
        {
            return DynValue.Nil;
        }

        Table settings = new(_script);
        settings.Set("screenWidth", DynValue.NewNumber(screen.Width));
        settings.Set("screenHeight", DynValue.NewNumber(screen.Height));
        if (screen.Fonts is null)
        {
            return DynValue.NewTable(settings);
        }

        Table fontHeights = new(_script);
        fontHeights.Set(SMALL_FONT_NAME, DynValue.NewNumber(screen.Fonts.Small.LineHeight));
        fontHeights.Set(MEDIUM_FONT_NAME, DynValue.NewNumber(screen.Fonts.Medium.LineHeight));
        settings.Set("fontHeightMap", DynValue.NewTable(fontHeights));

        Table characterWidths = new(_script);
        characterWidths.Set(SMALL_FONT_NAME, DynValue.NewTable(CreateCharacterWidthTable(screen.Fonts.Small)));
        characterWidths.Set(MEDIUM_FONT_NAME, DynValue.NewTable(CreateCharacterWidthTable(screen.Fonts.Medium)));
        settings.Set("characterWidthMap", DynValue.NewTable(characterWidths));
        return DynValue.NewTable(settings);
    }

    private Table CreateCharacterWidthTable(FontMetrics font)
    {
        Table characterWidths = new(_script);
        foreach ((int characterCode, int width) in font.CharacterWidthMap)
        {
            characterWidths.Set(characterCode, DynValue.NewNumber(width));
        }
        return characterWidths;
    }

    private DynValue CreateGameTime()
    {
        Table gameTime = new(_script);
        gameTime.Set("getYear", DynValue.NewCallback((_, _) => DynValue.NewNumber(GAME_YEAR)));
        gameTime.Set("getMonth", DynValue.NewCallback((_, _) => DynValue.NewNumber(GAME_MONTH_FROM_ZERO)));
        gameTime.Set("getDay", DynValue.NewCallback((_, _) => DynValue.NewNumber(GAME_DAY_FROM_ZERO)));
        gameTime.Set("getHour", DynValue.NewCallback((_, _) => DynValue.NewNumber(GAME_HOUR)));
        gameTime.Set("getMinutes", DynValue.NewCallback((_, _) => DynValue.NewNumber(GAME_MINUTES)));
        gameTime.Set("getWorldAgeHours", DynValue.NewCallback((_, _) => DynValue.NewNumber(WorldAgeHours)));
        return DynValue.NewTable(gameTime);
    }

    private DynValue CreatePlayer()
    {
        Table descriptor = new(_script);
        descriptor.Set("getForename", DynValue.NewCallback((_, _) => DynValue.NewString(CharacterForename)));
        descriptor.Set("getSurname", DynValue.NewCallback((_, _) => DynValue.NewString(CharacterSurname)));

        Table bodyDamage = new(_script);
        bodyDamage.Set("getHealth", DynValue.NewCallback((_, _) => DynValue.NewNumber(Health)));
        bodyDamage.Set("HasInjury", DynValue.NewCallback((_, _) => DynValue.NewBoolean(HasInjury)));
        bodyDamage.Set("isInfected", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsInfected)));
        bodyDamage.Set("getNumPartsBitten", DynValue.NewCallback((_, _) => DynValue.NewNumber(BittenPartCount)));

        Table chunk = new(_script);
        chunk.Set("flagForHotSave", DynValue.NewCallback((_, _) => SaveLiveSavePart(LIVE_SAVE_BACKGROUND_PART)));
        Table square = new(_script);
        square.Set("getChunk", DynValue.NewCallback((_, _) => DynValue.NewTable(chunk)));

        Table player = new(_script);
        player.Set("getPlayerNum", DynValue.NewCallback((_, _) => DynValue.NewNumber(0)));
        player.Set("isDead", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsPlayerDead)));
        player.Set("isAsleep", DynValue.NewCallback((_, _) => DynValue.NewBoolean(IsPlayerAsleep)));
        player.Set("getDescriptor", DynValue.NewCallback((_, _) => DynValue.NewTable(descriptor)));
        player.Set("getHoursSurvived", DynValue.NewCallback((_, _) => DynValue.NewNumber(HoursSurvived)));
        player.Set("getZombieKills", DynValue.NewCallback((_, _) => DynValue.NewNumber(ZombieKills)));
        player.Set("getBodyDamage", DynValue.NewCallback((_, _) => DynValue.NewTable(bodyDamage)));
        player.Set("getCurrentSquare", DynValue.NewCallback((_, _) => DynValue.NewTable(square)));
        return DynValue.NewTable(player);
    }

    private Table CreateGlobalObjects()
    {
        Table globalObjects = new(_script);
        globalObjects.Set("getSystemCount", DynValue.NewCallback((_, _) => DynValue.NewNumber(GlobalObjectSystemNames.Count)));
        globalObjects.Set("getSystemByIndex", DynValue.NewCallback((_, arguments) =>
        {
            string systemName = GlobalObjectSystemNames[(int)arguments[0].Number];
            Table system = new(_script);
            system.Set("getName", DynValue.NewCallback((_, _) => DynValue.NewString(systemName)));
            system.Set("save", DynValue.NewCallback((_, _) => SaveLiveSavePart(systemName)));
            return DynValue.NewTable(system);
        }));
        return globalObjects;
    }

    private Table CreateSavingSingleton(string saveFunctionName, string partName)
    {
        Table instance = new(_script);
        instance.Set(saveFunctionName, DynValue.NewCallback((_, _) => SaveLiveSavePart(partName)));
        Table singletonClass = new(_script);
        singletonClass.Set("getInstance", DynValue.NewCallback((_, _) => DynValue.NewTable(instance)));
        return singletonClass;
    }

    private List<int> ListVehicleIdsInWorld() => [.. LoadedVehicleIds.Where(vehicleId => !VehicleIdsRemovedFromWorld.Contains(vehicleId))];

    private DynValue CreateCell()
    {
        Table cell = new(_script);
        cell.Set("getVehicles", DynValue.NewCallback((_, _) =>
        {
            if (IsVehicleListBroken)
            {
                throw new ScriptRuntimeException("This version of the game keeps its cars another way.");
            }

            List<int> vehicleIds = ListVehicleIdsInWorld();
            Table vehicleSet = new(_script);
            vehicleSet.Set("iterator", DynValue.NewCallback((_, _) =>
            {
                int nextIndex = 0;
                Table iterator = new(_script);
                iterator.Set("hasNext", DynValue.NewCallback((_, _) => DynValue.NewBoolean(nextIndex < vehicleIds.Count)));
                iterator.Set("next", DynValue.NewCallback((_, _) => DynValue.NewTable(CreateVehicle(vehicleIds[nextIndex++]))));
                return DynValue.NewTable(iterator);
            }));
            return DynValue.NewTable(vehicleSet);
        }));
        return DynValue.NewTable(cell);
    }

    private Table CreateVehicle(int vehicleId)
    {
        Table vehicle = new(_script);
        vehicle.Set("isRemovedFromWorld", DynValue.NewCallback((_, _) => DynValue.NewBoolean(VehicleIdsRemovedFromWorld.Contains(vehicleId))));
        vehicle.Set("exit", DynValue.NewCallback((_, arguments) =>
        {
            if (!arguments[1].IsNil())
            {
                throw new ScriptRuntimeException("Only a car nobody gets out of may be written this way.");
            }

            SaveLiveSavePart(WRITTEN_VEHICLE_PREFIX + vehicleId.ToString(CultureInfo.InvariantCulture));
            return DynValue.False;
        }));
        return vehicle;
    }

    private DynValue SaveLiveSavePart(string partName)
    {
        if (partName == FailingLiveSavePart)
        {
            throw new ScriptRuntimeException($"The {partName} could not be saved.");
        }

        _savedLiveSaveParts.Add(partName);
        OnLiveSavePart?.Invoke(partName);
        return DynValue.Nil;
    }

    private DynValue KeepDrawnText(CallbackArguments arguments, string callName, TextAlignment alignment)
    {
        RequireArgumentCount(arguments, DRAW_STRING_ARGUMENT_COUNT, callName);
        DrawnTexts.Add(new DrawnText(
            arguments[DRAWN_TEXT_ARGUMENT_INDEX].String,
            new ScreenPoint(arguments[DRAWN_TEXT_X_ARGUMENT_INDEX].Number, arguments[DRAWN_TEXT_Y_ARGUMENT_INDEX].Number),
            alignment,
            ReadColor(arguments, DRAWN_TEXT_RED_ARGUMENT_INDEX)));
        return DynValue.Nil;
    }

    private DynValue CreateTextManager()
    {
        Table textManager = new(_script);
        textManager.Set("DrawStringCentre", DynValue.NewCallback((_, arguments) =>
        {
            LastDrawnText = arguments[DRAWN_TEXT_ARGUMENT_INDEX].String;
            return DynValue.Nil;
        }));
        textManager.Set("DrawString", DynValue.NewCallback((_, arguments) => KeepDrawnText(arguments, "DrawString", TextAlignment.Left)));
        textManager.Set("DrawStringRight", DynValue.NewCallback((_, arguments) => KeepDrawnText(arguments, "DrawStringRight", TextAlignment.Right)));
        textManager.Set("getFontHeight", DynValue.NewCallback((_, _) => DynValue.NewNumber(FONT_HEIGHT)));
        return DynValue.NewTable(textManager);
    }
}

internal sealed record UserInterfaceScreen(int Width, int Height, GameFonts? Fonts);

internal sealed record GameFonts(FontMetrics Small, FontMetrics Medium);

internal sealed record FontMetrics(int LineHeight, IReadOnlyDictionary<int, int> CharacterWidthMap)
{
    /// <summary>
    /// The game gives no room to a letter that its font lacks.
    /// </summary>
    public int Measure(string text) => text.Sum(letter => CharacterWidthMap.GetValueOrDefault(letter));
}

internal enum ModOptionsPage
{
    None,

    StandIn,

    GameScript
}

internal readonly record struct SliderReading(double OptionValue, double? ControlValue, string? LabelText, double? ControlMaximum);

internal readonly record struct TickBoxReading(bool OptionValue, bool? ControlValue);

internal sealed record ModBackupRow(
    string Save,
    string File,
    long UnixMilliseconds,
    string TimeText,
    string Why,
    string Completeness,
    long SizeBytes,
    string GameDateText,
    string CharacterName,
    string PlayerState,
    ModCharacterFacts? Facts,
    string? Trouble);

internal sealed record ModCharacterFacts(int HoursSurvived, int Kills, string Condition);

internal sealed record ModActivity(string Kind, string Stage, string Text, bool IsWarning, int? ProgressPercent = null);

internal readonly record struct ScreenPoint(double X, double Y);

internal readonly record struct DrawnColor(double Red, double Green, double Blue, double Alpha);

internal sealed record DrawnText(string Text, ScreenPoint Place, TextAlignment Alignment, DrawnColor Color);

internal enum TextAlignment
{
    Left,
    Right,
}

internal sealed record DrawnShape(ScreenPoint First, ScreenPoint Second, ScreenPoint Third, ScreenPoint Fourth, DrawnColor Color);

internal sealed record DrawnPicture(
    string PicturePath,
    ScreenPoint TopLeft,
    ScreenPoint TopRight,
    ScreenPoint BottomRight,
    ScreenPoint BottomLeft,
    double Alpha)
{
    private const double DEGREES_PER_RADIAN = 180 / Math.PI;

    /// <summary>
    /// Positive is clockwise on the screen.
    /// </summary>
    public double TurnDegrees => Math.Atan2(TopRight.Y - TopLeft.Y, TopRight.X - TopLeft.X) * DEGREES_PER_RADIAN;

    public ScreenPoint BottomMiddle => new((BottomLeft.X + BottomRight.X) / 2, (BottomLeft.Y + BottomRight.Y) / 2);

    public double Width => Math.Sqrt(Square(TopRight.X - TopLeft.X) + Square(TopRight.Y - TopLeft.Y));

    public double Height => Math.Sqrt(Square(BottomLeft.X - TopLeft.X) + Square(BottomLeft.Y - TopLeft.Y));

    public ScreenPoint PointAt(double widthShare, double heightShare) => new(
        TopLeft.X + (TopRight.X - TopLeft.X) * widthShare + (BottomLeft.X - TopLeft.X) * heightShare,
        TopLeft.Y + (TopRight.Y - TopLeft.Y) * widthShare + (BottomLeft.Y - TopLeft.Y) * heightShare);

    private static double Square(double value) => value * value;
}

internal readonly record struct ModCommandOutcome(bool WasAsked, string? Problem);
