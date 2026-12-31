-- Every key here is also in ModProtocol.cs.

BetterSaves = BetterSaves or {}

local MOD_VERSION = "1.0.5"
local PROTOCOL_VERSION = 1

local REQUIRED_WATCHER_VERSION = "0.1.0"

local WATCHER_FILE_NAME = "BetterSaves/watcher.txt"
local BACKUPS_FILE_NAME = "BetterSaves/backups.txt"
local MOD_FILE_NAME = "BetterSaves/mod.txt"
local SETTINGS_FILE_NAME = "BetterSaves/settings.txt"
local COMMAND_FILE_NAME = "BetterSaves/command.txt"
local DELETED_SAVES_FILE_NAME = "BetterSaves/deleted.txt"
local TERMINATOR_KEY = "end"
local TERMINATOR_VALUE = "1"

local PICTURES = {
    LUA_DIRECTORY_NAME = "Lua",
    CHANNEL_DIRECTORY_NAME = "BetterSaves",
    DIRECTORY_NAME = "pictures",
    FILE_NAME_PATTERN = "^better%-saves%-%x+%.png$",
}

local RELEASE = {
    MOD_ID = "BetterSaves",
    FILE_NAME = "Setup/release.txt",
    CHANNEL_FILE_NAME = "BetterSaves/release.txt",
    VERSION_KEY = "helperVersion",
    FINGERPRINT_KEY = "helperSha256",
    FINGERPRINT_LENGTH = 64,
    REPOSITORY_KEY = "repository",
}

local WATCHER_POLL_INTERVAL_MS = 500
local REPORT_INTERVAL_MS = 5000
local REQUEST_MAXIMUM_AGE_MS = 60000
local HEARTBEAT_MAXIMUM_AGE_MS = 90000
local FIRST_ANSWER_WAIT_MS = 8000
local SETTINGS_ANSWER_TIMEOUT_MS = 20000
local COMMAND_WAIT = {
    ANSWER_MS = 15000,
    BUSY_MS = 180000,
    AFTER_BUSY_MS = 5000,
    SILENCE_MS = 45000,
    WORKING_MS = 900000,
    DEADLINE_MARGIN_MS = 20000,
    RESTORE_MS = 200000,
}
local RESTORE_RELOAD_MAXIMUM_AGE_MS = 300000
local ACTIVITY_VISIBLE_MS = 20000

local FULL_SAVE = {
    PAUSE_SETTLE_MS = 2000,
    -- Earlier a new survivor is still fading in, and a tree in front still hides them.
    FIRST_PICTURE_DELAY_MS = 1000,
}

local SAVE_PICTURE_PATH = "%s/Saves/%s/thumb.png"

local LIVE_SAVE = {
    FRAME_WATCH_AFTER_MS = 2500,
    FRAME_BASELINE_SECOND_COUNT = 3,
    MILLISECONDS_PER_SECOND = 1000,
    PART_VEHICLES = "cars",
    PART_GLOBAL_OBJECTS = "objects",
    PART_RADIO = "radio",
    PART_FISHING = "fishing",
    PART_BACKGROUND_SAVE = "background",
    PART_SEPARATOR = ",",
    VEHICLES_PER_PART = 5,
}

local MILLISECONDS_PER_MINUTE = 60000
local MINUTES_PER_HOUR = 60
local HOURS_PER_DAY = 24

local NOTICE_VISIBLE_MS = 6000
local WARNING_VISIBLE_MS = 15000
local NOTICE_FADE_MS = 1500
local NOTICE_TOP_FRACTION_OF_SCREEN = 0.06
local INFO_COLOR = { red = 0.78, green = 1.0, blue = 0.78 }
local WARNING_COLOR = { red = 1.0, green = 0.5, blue = 0.3 }

local INDICATOR = {
    PICTURE_PATH = "media/ui/survival_guide_spiffo/spiffo_inventory.png",
    VISIBLE_LEFT_SHARE = 0.041,
    VISIBLE_TOP_SHARE = 0.214,
    VISIBLE_RIGHT_SHARE = 0.972,
    VISIBLE_BOTTOM_SHARE = 0.889,
    MOODLE_SIZES = { 32, 48, 64, 80, 96, 128 },
    MOODLE_SIZE_SCALES_WITH_TEXT = 7,
    FALLBACK_HEIGHT_IN_LINES = 2.5,
    GROUND_HEIGHT = 15,
    RIGHT = 14,
    PUSH_MS = 640,
    SQUASH_MS = 220,
    SPRING_MS = 100,
    UPRIGHT = { degrees = 0, width = 1, height = 1 },
    SQUASHED = { degrees = 2.5, width = 1.04, height = 0.92 },
    SPRUNG = { degrees = -1, width = 0.985, height = 1.03 },
    MINIMUM_MS = 1400,
    FADE_IN_MS = 150,
    HOP_MS = 380,
    HOP_HEIGHT = 7,
    LANDING_MS = 80,
    LANDED = { degrees = 0, width = 1.025, height = 0.95 },
    DONE_MS = 2000,
    FADE_OUT_MS = 800,
    GIVE_UP_MS = 90000,
    PUFF_MS = 320,
    PUFF_START = 4,
    PUFF_TRAVEL = 12,
    PUFF_SIZE = 3,
    PUFF_SHRINK = 0.4,
    PUFF_OPACITY = 0.95,
    PUFF_COLOR = { red = 0.98, green = 0.96, blue = 0.9 },
    FLAPS = {
        { xShare = 0.3, yShare = 0.6, directions = { { -0.9, -0.45 }, { -0.5, -0.9 } } },
        { xShare = 0.88, yShare = 0.56, directions = { { 0.5, -0.9 }, { 0.9, -0.45 } } },
    },
    SHADOW_OFFSET = 1,
}

local PLAYER_STATE_ALIVE = "alive"
local PLAYER_STATE_DEAD = "dead"
local PLAYER_STATE_UNKNOWN = ""

-- The game never tells the player about a hidden one, which comes from a scratch or a cut.
local INFECTION = { NONE = "", BITE = "bite", HIDDEN = "hidden" }

-- The words and limits are those of the game's own injury moodle.
local CONDITION = {
    FULL_HEALTH = 100,
    HEALTHY = "healthy",
    LITTLE_HURT = "a little hurt",
    LITTLE_HURT_OVER = 20,
    WORSE = {
        { lostHealthOver = 75, word = "critical injuries" },
        { lostHealthOver = 60, word = "severe injuries" },
        { lostHealthOver = 40, word = "injured" },
    },
}

-- The facts travel behind the character's name, since the list of helper 1.0.1 has no place for them.
local FACTS = { FORMAT = " (%s h, %s kills, %s)", PATTERN = "%s*%((%d+) h, (%d+) kills, ([%a ]+)%)$" }

local NOTICE_KIND_WARNING = "warn"
local NOTICE_KIND_BACKUP = "backup"
local FALSE_VALUE = "0"
local TRUE_VALUE = "1"

local RESULT_SAVED = "ok"
local RESULT_SAVED_LIVE = "ok:live"
local RESULT_SKIPPED_DEAD = "skipped:dead"
local RESULT_SKIPPED_NO_PLAYER = "skipped:noplayer"
local RESULT_FAILED_NO_SAVE_FUNCTION = "failed:nosavefunction"
local RESULT_FAILED_PREFIX = "failed:"

local SETTINGS_SENT_TEXT = "Better Saves: sending the new settings..."
local SETTINGS_NOT_TAKEN_TEXT = "Better Saves has NOT taken the new settings. They apply once it runs."

-- A script may hold two hundred names of its own and a function may reach sixty of them, so what belongs
-- together is kept in one table.

local COMMAND = { BACKUP_NOW = "backup-now", RESTORE = "restore", OPEN_FOLDER = "open-folder", DELETE_BACKUPS = "delete-backups" }

local COMMAND_STATE = { WORKING = "working", READY = "ready", DONE = "done", FAILED = "failed" }

local STAGE = { SENT = "sent", WORKING = "working", LEAVING = "leaving", DONE = "done", FAILED = "failed" }

local HEALTH = { PROTECTED = "protected", CHECKING = "checking", MISSING = "missing", STOPPED = "stopped", OUTDATED = "outdated" }

local TEXT = {
    BACKUP_SENT = "Asking for a backup...",
    BACKUP_WORKING = "Making the backup...",
    BACKUP_DONE = "The backup is made.",
    RESTORE_SENT = "Asking for the backup...",
    RESTORE_WORKING = "Checking and unpacking the backup...",
    RESTORE_LEAVING = "Backup ready. Going to the main menu...",
    RESTORE_WAITING = "Backup ready. It goes in place once the game closes the save.",
    RESTORE_LEAVE_YOURSELF = "Backup ready. Quit to the main menu to put it in place.",
    RESTORE_DONE = "The backup is in place.",
    RESTORE_LOADING = "The backup is in place. Loading it...",
    RESTORE_NOTICE = "Better Saves: you are playing the backup you went back to.",
    FOLDER_SENT = "Asking Better Saves to open the folder...",
    FOLDER_DONE = "Opened in File Explorer",
    DELETE_SENT = "Deleting the backups...",
    DELETE_DONE = "The backups are in the Recycle Bin.",
    DELETE_CUT_OFF = "Better Saves stopped before it had finished.",
    BACKING_UP = "Backing up...",
    BACKED_UP = "Backed up",
    NOT_ANSWERING = "Better Saves is not answering. Nothing was changed.",
    WAITING_FOR_BUSY = "Finishing a backup first. Yours is next.",
    BUSY_TOO_LONG = "Better Saves was busy for too long. Nothing was changed.",
    STOPPED_WORKING = "Better Saves stopped before it had finished. Nothing was changed.",
    WORKING_TOO_LONG = "Better Saves did not finish in time. Nothing was changed.",
    RESTORE_NOT_FINISHED = "The backup was not put in place in time. Nothing was changed.",
    BUSY = "Better Saves is still busy with the last thing you asked for.",
    NO_SAVE_LOADED = "No save is loaded.",
    COMMAND_FAILED = "It did not work. Nothing was changed.",
    AGE_NOW = "just now",
    AGE_MINUTES = " min ago",
    AGE_HOURS = " h ago",
    AGE_DAYS = " d ago",
}

local COMMAND_LINE_MAP = {
    [COMMAND.BACKUP_NOW] = { sent = TEXT.BACKUP_SENT, working = TEXT.BACKUP_WORKING, done = TEXT.BACKUP_DONE },
    [COMMAND.RESTORE] = { sent = TEXT.RESTORE_SENT, working = TEXT.RESTORE_WORKING, done = TEXT.RESTORE_DONE },
    [COMMAND.OPEN_FOLDER] = { sent = TEXT.FOLDER_SENT, working = TEXT.FOLDER_SENT, done = TEXT.FOLDER_DONE },
    [COMMAND.DELETE_BACKUPS] = { sent = TEXT.DELETE_SENT, working = TEXT.DELETE_SENT, done = TEXT.DELETE_DONE, cutOff = TEXT.DELETE_CUT_OFF },
}

-- Package.wxs puts the entry into the Start menu.
local START_ENTRY = { HOW_TO_START = "Open Better Saves - Start in the Windows Start menu.", FIRST_WATCHER_VERSION = "1.0.1" }

local MOD_OPTIONS_ID = "BetterSaves"
local MOD_OPTIONS_TITLE = "Better Saves"
local SETTING_KIND_NUMBER = "number"
local SETTING_KIND_FLAG = "flag"
local SLIDER_SHIFT_STEP_COUNT = 10

-- Every key here is also in ModProtocol.cs.
local BACKUP_INTERVAL_KEY = "backupIntervalSeconds"
-- A helper before 1.0.4 can still have this off, and the options page no longer turns it on.
local SAVE_GAME_KEY = "saveGameBeforeBackup"
local UPDATE_KEY = "updateAutomatically"
local SETTING_DEFINITIONS = {
    {
        key = BACKUP_INTERVAL_KEY, kind = SETTING_KIND_NUMBER, fallback = 60, minimum = 30, maximum = 300, step = 10,
        label = "Seconds between backups",
    },
    {
        key = "maxBackupCount", kind = SETTING_KIND_NUMBER, fallback = 50, minimum = 20, maximum = 200, step = 1,
        label = "Newest backups kept per save",
    },
    {
        key = "dailyBackupCount", kind = SETTING_KIND_NUMBER, fallback = 7, minimum = 0, maximum = 30, step = 1,
        label = "Older real days with a backup each",
    },
    {
        key = "deleteBackupsOfDeletedGames", kind = SETTING_KIND_FLAG, fallback = true,
        label = "Delete backups of deleted games",
        tooltip = "30 days after you delete the game on the Load screen.",
    },
    {
        key = "showNotices", kind = SETTING_KIND_FLAG, fallback = true,
        label = "Show Spiffo while a backup is made",
        tooltip = "Warnings always show.",
    },
    {
        key = "startWithWindows", kind = SETTING_KIND_FLAG, fallback = true,
        label = "Start the helper with Windows",
        tooltip = "Off, open Better Saves - Start in the Windows Start menu before you play.",
    },
    {
        key = UPDATE_KEY, kind = SETTING_KIND_FLAG, fallback = true,
        label = "Update the helper automatically",
        tooltip = "Off, Better Saves only tells you when a new version is available.",
    },
}

local state = {
    isActive = false,
    sessionId = "",
    lastPollMs = 0,
    lastReportMs = 0,
    reportedPlayerState = PLAYER_STATE_UNKNOWN,
    reportedInfection = INFECTION.NONE,
    lastSeenRequestId = 0,
    lastRequestId = 0,
    lastRequestResult = "",
    lastFullSaveMs = 0,
    wasLastFullSaveRequested = false,
    lastFullSaveDurationMs = 0,
    lastFullSaveWorldAgeHours = nil,
    backupIntervalSeconds = nil,
    pausedSinceMs = 0,
    isGamePaused = false,
    isFullSaveWelcome = false,
    firstPicture = nil,
    isSavingOnRequest = false,
    liveSave = nil,
    lastLiveSave = nil,
    frames = { lastTickMs = 0, secondStartedMs = 0, longestThisSecondMs = 0, recentLongestMs = {}, watch = nil },
    shownNoticeId = 0,
    toldNoticeId = 0,
    showNotices = true,
    lastHeartbeatMs = 0,
    hasWatcherStopped = false,
    notice = nil,
    indicator = nil,
    unsentSettingMap = {},
    pendingSettingMap = {},
    sentSettingsRevision = 0,
    watcherSettingsRevision = 0,
    settingsSentAtMs = 0,
    isSettingsAnswerAwaited = false,
    wasSettingsDelayWarned = false,
    hasTurnedGameSavesOn = false,
    loadedAtMs = 0,
    firstLookMs = nil,
    hasWatcherFile = false,
    watcherVersion = "",
    judgedWatcherVersion = nil,
    isWatcherOutdated = true,
    isReleaseNewer = false,
    hasReadRelease = false,
    releasedHelperVersion = nil,
    helperUpdateState = "",
    isHelperUpdatedByHand = false,
    backupList = { revision = 0, saves = {}, saveMap = {} },
    readBackupsRevision = 0,
    command = nil,
    answeredCommandId = 0,
    hasLeftForRestore = false,
    watcherAnswer = { isKnown = false, commandId = 0, commandState = "", commandText = "", deadlineMs = 0, isBusy = false },
    watcherBusySeenAtMs = 0,
    activity = nil,
    diedAtMs = 0,
    problems = {},
}

local settingOptionMap = {}

-- Whole numbers go out without a decimal point or an exponent, whatever the game's number formatting does.
local function toWholeNumberText(value)
    return tostring(math.floor(value + 0.5))
end

local function toSingleLine(text)
    return (string.gsub(tostring(text), "[\r\n]", " "))
end

local function isEmpty(map)
    for _ in pairs(map) do
        return false
    end
    return true
end

local function tryGet(readValue, fallback)
    local succeeded, value = pcall(readValue)
    if succeeded and value ~= nil then
        return value
    end
    return fallback
end

local reportedProblemMap = {}

-- The extras run through this, so a failure in them never stops a save or breaks the game's own screens.
local function runGuarded(taskName, task, firstArgument, secondArgument)
    local succeeded, problem = pcall(task, firstArgument, secondArgument)
    if not succeeded and not reportedProblemMap[taskName] then
        reportedProblemMap[taskName] = true
        local problemLine = taskName .. " failed: " .. toSingleLine(problem)
        state.problems[#state.problems + 1] = problemLine
        print("[BetterSaves] " .. problemLine)
    end
    return succeeded
end

local function readNumber(valueMap, key)
    local text = valueMap[key]
    if text == nil then
        return nil
    end
    return tonumber(text)
end

local function showNotice(text, isWarning, isAnswerToPlayer)
    state.notice = {
        text = text,
        isWarning = isWarning,
        isAnswerToPlayer = isAnswerToPlayer == true,
        shownAtMs = getTimestampMs(),
        visibleMs = isWarning and WARNING_VISIBLE_MS or NOTICE_VISIBLE_MS,
    }
end

local function isAnswerToPlayerVisible()
    local notice = state.notice
    if not notice or not notice.isAnswerToPlayer then
        return false
    end
    local elapsedMs = getTimestampMs() - notice.shownAtMs
    return elapsedMs >= 0 and elapsedMs < notice.visibleMs
end

local function readGameMode()
    local gameMode = getWorld():getGameMode()
    if type(gameMode) == "string" then
        return gameMode
    end
    return gameMode:toString()
end

local function readPlayerState(player)
    if not player then
        return PLAYER_STATE_UNKNOWN
    end
    if tryGet(function() return player:isDead() end, false) then
        return PLAYER_STATE_DEAD
    end
    return PLAYER_STATE_ALIVE
end

local function readCharacterName(player)
    local descriptor = player:getDescriptor()
    return descriptor:getForename() .. " " .. descriptor:getSurname()
end

local function readCondition(player)
    if readPlayerState(player) == PLAYER_STATE_DEAD then
        return PLAYER_STATE_DEAD
    end
    local bodyDamage = player:getBodyDamage()
    local lostHealth = CONDITION.FULL_HEALTH - bodyDamage:getHealth()
    for _, injury in ipairs(CONDITION.WORSE) do
        if lostHealth > injury.lostHealthOver then
            return injury.word
        end
    end
    local isHurt = lostHealth > CONDITION.LITTLE_HURT_OVER or bodyDamage:HasInjury()
    return isHurt and CONDITION.LITTLE_HURT or CONDITION.HEALTHY
end

function INFECTION.read(player)
    local bodyDamage = tryGet(function() return player:getBodyDamage() end, nil)
    if not tryGet(function() return bodyDamage:isInfected() end, false) then
        return INFECTION.NONE
    end
    return tryGet(function() return bodyDamage:getNumPartsBitten() > 0 end, false) and INFECTION.BITE or INFECTION.HIDDEN
end

local function describeFacts(player)
    return tryGet(function()
        local hoursText = toWholeNumberText(math.floor(player:getHoursSurvived()))
        return string.format(FACTS.FORMAT, hoursText, toWholeNumberText(player:getZombieKills()), readCondition(player))
    end, "")
end

-- Returns the name alone, and nil for the facts of a backup from before version 1.0.3.
local function splitFacts(characterText)
    local factsIndex, _, hoursText, killsText, condition = string.find(characterText, FACTS.PATTERN)
    if not factsIndex then
        return characterText, nil
    end
    return string.sub(characterText, 1, factsIndex - 1), { hoursSurvived = tonumber(hoursText), kills = tonumber(killsText), condition = condition }
end

local function toTwoDigits(value)
    local digits = toWholeNumberText(value)
    return #digits < 2 and "0" .. digits or digits
end

-- The game counts months and days from zero.
local function readGameDateText()
    local gameTime = getGameTime()
    return toWholeNumberText(gameTime:getYear()) .. "-" .. toTwoDigits(gameTime:getMonth() + 1) .. "-" .. toTwoDigits(gameTime:getDay() + 1)
        .. " " .. toTwoDigits(gameTime:getHour()) .. ":" .. toTwoDigits(gameTime:getMinutes())
end

local function isAsleep(player)
    return tryGet(function() return player:isAsleep() == true end, false)
end

-- The world map pauses the game too, but there the player pans and zooms, so it does not count.
local function readIsPausedForFullSave()
    if ISWorldMap_instance and ISWorldMap_instance:isVisible() then
        return false
    end
    if isGamePaused() then
        return true
    end
    local mainScreen = MainScreen and MainScreen.instance
    return mainScreen ~= nil and mainScreen.inGame == true and mainScreen:isVisible() == true
end

local function readWorldAgeHours()
    local worldAgeHours = tryGet(function() return getGameTime():getWorldAgeHours() end, nil)
    return type(worldAgeHours) == "number" and worldAgeHours or nil
end

local function hasWorldRunSinceFullSave()
    local worldAgeHours = readWorldAgeHours()
    if worldAgeHours == nil or state.lastFullSaveWorldAgeHours == nil then
        return true
    end
    return worldAgeHours > state.lastFullSaveWorldAgeHours
end

local function readSleepFullSaveGapMs()
    local intervalSeconds = state.backupIntervalSeconds
    if intervalSeconds == nil then
        for _, definition in ipairs(SETTING_DEFINITIONS) do
            if definition.key == BACKUP_INTERVAL_KEY then
                intervalSeconds = definition.fallback
            end
        end
    end
    return intervalSeconds * LIVE_SAVE.MILLISECONDS_PER_SECOND
end

-- A clock set back counts as a full save long ago.
local function isFullSaveWelcome(player, nowMs)
    if readPlayerState(player) ~= PLAYER_STATE_ALIVE then
        return false
    end
    if not hasWorldRunSinceFullSave() then
        return false
    end

    local sinceFullSaveMs = nowMs - state.lastFullSaveMs
    local isClockSetBack = sinceFullSaveMs < 0
    if isAsleep(player) then
        return isClockSetBack or sinceFullSaveMs >= readSleepFullSaveGapMs()
    end
    if state.pausedSinceMs == 0 or nowMs - state.pausedSinceMs < FULL_SAVE.PAUSE_SETTLE_MS then
        return false
    end
    return isClockSetBack or state.lastFullSaveMs < state.pausedSinceMs
end

local function noteFullSave(finishedMs, wasRequested, durationMs)
    state.lastFullSaveMs = finishedMs
    state.lastFullSaveWorldAgeHours = readWorldAgeHours()
    state.wasLastFullSaveRequested = wasRequested
    state.lastFullSaveDurationMs = durationMs
    state.isFullSaveWelcome = false
end

local function hasModStorage()
    return type(getModStorage) == "function"
end

local function openWriter(fileName)
    if hasModStorage() then
        return getModStorage():writer(fileName)
    end
    return getFileWriter(fileName, true, false)
end

local function openReader(fileName)
    if hasModStorage() then
        return getModStorage():reader(fileName)
    end
    return getFileReader(fileName, false)
end

-- A failed write must not raise an error in the game on every tick, since the next write tries again.
local function writeLines(fileName, lines)
    pcall(function()
        local writer = openWriter(fileName)
        if writer then
            writer:write(table.concat(lines, "\n") .. "\n")
            writer:close()
        end
    end)
end

-- Closes the reader it is given.
local function readPairs(reader)
    local valueMap = {}
    local line = reader:readLine()
    while line do
        local separatorIndex = string.find(line, "=")
        if separatorIndex and separatorIndex > 1 then
            valueMap[string.sub(line, 1, separatorIndex - 1)] = string.sub(line, separatorIndex + 1)
        end
        line = reader:readLine()
    end
    reader:close()
    return valueMap
end

-- Returns nil for a file that is missing, half written or from another protocol, and whether the file is there.
local function readValues(fileName)
    local valueMap = nil
    local isFileThere = true
    local wasRead = pcall(function()
        local reader = openReader(fileName)
        if not reader then
            isFileThere = false
            return
        end
        valueMap = readPairs(reader)
    end)

    if not wasRead or not valueMap then
        return nil, isFileThere
    end
    if valueMap[TERMINATOR_KEY] ~= TERMINATOR_VALUE or readNumber(valueMap, "protocol") ~= PROTOCOL_VERSION then
        return nil, isFileThere
    end
    return valueMap, isFileThere
end

local function passOnRelease()
    if type(getModFileReader) ~= "function" then
        return
    end
    local reader = getModFileReader(RELEASE.MOD_ID, RELEASE.FILE_NAME, false)
    if not reader then
        return
    end

    local valueMap = readPairs(reader)
    local version = valueMap[RELEASE.VERSION_KEY] or ""
    local fingerprint = valueMap[RELEASE.FINGERPRINT_KEY] or ""
    local repository = valueMap[RELEASE.REPOSITORY_KEY] or ""
    local isVersion = string.match(version, "^%d+%.%d+%.%d+$") ~= nil
    local isFingerprint = #fingerprint == RELEASE.FINGERPRINT_LENGTH and string.match(fingerprint, "^%x+$") ~= nil
    local isRepository = string.match(repository, "^[%w%._%-]+/[%w%._%-]+$") ~= nil
    if not isVersion or not isFingerprint or not isRepository then
        return
    end

    state.releasedHelperVersion = version
    writeLines(RELEASE.CHANNEL_FILE_NAME, {
        "protocol=" .. PROTOCOL_VERSION,
        RELEASE.VERSION_KEY .. "=" .. version,
        RELEASE.FINGERPRINT_KEY .. "=" .. fingerprint,
        TERMINATOR_KEY .. "=" .. TERMINATOR_VALUE,
    })
end

local function writeReport()
    local nowMs = getTimestampMs()
    local player = tryGet(getPlayer, nil)
    local liveSave = state.lastLiveSave or {}
    local playerState = readPlayerState(player)
    local infection = INFECTION.read(player)

    if playerState == PLAYER_STATE_DEAD and state.reportedPlayerState ~= PLAYER_STATE_DEAD then
        state.diedAtMs = nowMs
        -- The watcher drops a scheduled backup of a dead character without a word.
        state.indicator = nil
    end

    writeLines(MOD_FILE_NAME, {
        "protocol=" .. PROTOCOL_VERSION,
        "modVersion=" .. MOD_VERSION,
        "reportUnixMs=" .. toWholeNumberText(nowMs),
        "sessionId=" .. state.sessionId,
        "gameMode=" .. toSingleLine(tryGet(readGameMode, "")),
        "saveName=" .. toSingleLine(tryGet(function() return getWorld():getWorld() end, "")),
        "playerState=" .. playerState,
        "infection=" .. infection,
        "gameVersion=" .. toSingleLine(tryGet(function() return getCore():getVersion() end, "")),
        "gameDateText=" .. tryGet(readGameDateText, ""),
        "characterName=" .. toSingleLine(player and tryGet(function() return readCharacterName(player) .. describeFacts(player) end, "") or ""),
        "hoursSurvived=" .. (player and tryGet(function() return string.format("%.1f", player:getHoursSurvived()) end, "") or ""),
        "lastRequestId=" .. toWholeNumberText(state.lastRequestId),
        "lastRequestResult=" .. state.lastRequestResult,
        "lastFullSaveUnixMs=" .. toWholeNumberText(state.lastFullSaveMs),
        "lastFullSaveRequested=" .. (state.wasLastFullSaveRequested and TRUE_VALUE or FALSE_VALUE),
        "lastFullSaveDurationMs=" .. toWholeNumberText(state.lastFullSaveDurationMs),
        "fullSaveWelcome=" .. (state.isFullSaveWelcome and TRUE_VALUE or FALSE_VALUE),
        "gamePaused=" .. (state.isGamePaused and TRUE_VALUE or FALSE_VALUE),
        "lastLiveSaveRequestId=" .. toWholeNumberText(liveSave.requestId or 0),
        "lastLiveSaveUnixMs=" .. toWholeNumberText(liveSave.finishedMs or 0),
        "lastLiveSaveDurationMs=" .. toWholeNumberText(liveSave.durationMs or 0),
        "lastLiveSavePartCount=" .. toWholeNumberText(liveSave.partCount or 0),
        "lastLiveSaveLongestPart=" .. (liveSave.longestPartName or ""),
        "lastLiveSaveLongestPartMs=" .. toWholeNumberText(liveSave.longestPartMs or 0),
        "lastLiveSaveFailedParts=" .. (liveSave.failedPartNames or ""),
        "lastLiveSaveFrameBeforeMs=" .. toWholeNumberText(liveSave.longestFrameBeforeMs or 0),
        "lastLiveSaveFrameDuringMs=" .. toWholeNumberText(liveSave.longestFrameDuringMs or 0),
        TERMINATOR_KEY .. "=" .. TERMINATOR_VALUE,
    })

    state.lastReportMs = nowMs
    state.reportedPlayerState = playerState
    state.reportedInfection = infection
end

-- Must run in every frame, since the game can save a dead character seconds before it raises OnPlayerDeath.
local function followPlayerState()
    if state.isActive and readPlayerState(tryGet(getPlayer, nil)) ~= state.reportedPlayerState then
        writeReport()
    end
end

-- The game writes the character up to a second after a live save has asked for it, so a bite in between must be known before the copy.
function INFECTION.follow()
    if INFECTION.read(tryGet(getPlayer, nil)) ~= state.reportedInfection then
        writeReport()
    end
end

local function toSettingText(definition, value)
    if definition.kind == SETTING_KIND_NUMBER then
        return toWholeNumberText(value)
    end
    return value and TRUE_VALUE or FALSE_VALUE
end

local function toSettingValue(definition, text)
    if text == nil then
        return nil
    end
    if definition.kind == SETTING_KIND_NUMBER then
        local number = tonumber(text)
        return number and math.floor(number + 0.5) or nil
    end
    if text == TRUE_VALUE then
        return true
    end
    if text == FALSE_VALUE then
        return false
    end
    return nil
end

local function writeSettingsFile()
    local lines = {
        "protocol=" .. PROTOCOL_VERSION,
        "settingsRevision=" .. toWholeNumberText(state.sentSettingsRevision),
    }
    for _, definition in ipairs(SETTING_DEFINITIONS) do
        local value = state.pendingSettingMap[definition.key]
        if value ~= nil then
            lines[#lines + 1] = definition.key .. "=" .. toSettingText(definition, value)
        end
    end
    if state.pendingSettingMap[SAVE_GAME_KEY] then
        lines[#lines + 1] = SAVE_GAME_KEY .. "=" .. TRUE_VALUE
    end
    lines[#lines + 1] = TERMINATOR_KEY .. "=" .. TERMINATOR_VALUE

    writeLines(SETTINGS_FILE_NAME, lines)
end

local function restoreSentSettings()
    local valueMap = readValues(SETTINGS_FILE_NAME)
    if not valueMap then
        return
    end

    state.sentSettingsRevision = readNumber(valueMap, "settingsRevision") or 0
    for _, definition in ipairs(SETTING_DEFINITIONS) do
        local value = toSettingValue(definition, valueMap[definition.key])
        if value ~= nil then
            state.pendingSettingMap[definition.key] = value
        end
    end
end

-- Higher than every number either side has used, so the watcher cannot take the change for an old one.
local function raiseSettingsRevision(nowMs)
    state.sentSettingsRevision = math.max(nowMs, math.max(state.sentSettingsRevision, state.watcherSettingsRevision) + 1)
end

local function sendSettingsChange()
    if isEmpty(state.unsentSettingMap) then
        return
    end

    -- Only what the player touched is sent, so a value the page cannot show exactly stays as config.json has it.
    for key, value in pairs(state.unsentSettingMap) do
        state.pendingSettingMap[key] = value
    end
    state.unsentSettingMap = {}

    local nowMs = getTimestampMs()
    raiseSettingsRevision(nowMs)
    state.settingsSentAtMs = nowMs
    state.isSettingsAnswerAwaited = true
    state.wasSettingsDelayWarned = false

    writeSettingsFile()
    showNotice(SETTINGS_SENT_TEXT, false, true)
end

local function findGreatestCommonDivisor(first, second)
    while second ~= 0 do
        first, second = second, first % second
    end
    return first
end

local function showOnOptionsPage(definition, value)
    local option = settingOptionMap[definition.key]
    if not option or value == nil or option:getValue() == value then
        return
    end

    -- Whatever a game update changes about its options page, this must never raise an error on every poll.
    pcall(function()
        local control = option.element

        if definition.kind == SETTING_KIND_NUMBER then
            -- A value between two steps gets a finer step, or the next Apply would send the rounded one.
            local fittingStep = option.step
            if value == math.floor(value) then
                fittingStep = findGreatestCommonDivisor(option.step, value)
            end
            if value < option.min or value > option.max or fittingStep ~= option.step then
                option.min = math.min(option.min, value)
                option.max = math.max(option.max, value)
                option.step = fittingStep
                if control then
                    control:setValues(option.min, option.max, option.step, option.step * SLIDER_SHIFT_STEP_COUNT, true)
                end
            end
        end

        option:setValue(value)

        -- The game redraws the number beside a slider only when the player moves it.
        if definition.kind == SETTING_KIND_NUMBER and control and control.label then
            control.label:setName(tostring(value))
        end
    end)
end

local function describeSeconds(seconds)
    local minutes = math.floor(seconds / 60)
    local remainingSeconds = seconds - minutes * 60
    if minutes == 0 then
        return toWholeNumberText(remainingSeconds) .. " s"
    end
    if remainingSeconds == 0 then
        return toWholeNumberText(minutes) .. " min"
    end
    return toWholeNumberText(minutes) .. " min " .. toWholeNumberText(remainingSeconds) .. " s"
end

local function describeSettings(valueMap)
    local intervalSeconds = readNumber(valueMap, BACKUP_INTERVAL_KEY)

    return "Better Saves: settings saved. Backup every " .. (intervalSeconds and describeSeconds(intervalSeconds) or "?")
        .. ", keeping " .. (valueMap.maxBackupCount or "?") .. "."
end

local function syncSettings(valueMap)
    state.showNotices = valueMap.showNotices ~= FALSE_VALUE
    state.backupIntervalSeconds = readNumber(valueMap, BACKUP_INTERVAL_KEY) or state.backupIntervalSeconds

    local watcherRevision = readNumber(valueMap, "settingsRevision")
    if not watcherRevision then
        return
    end
    state.watcherSettingsRevision = watcherRevision

    if not isEmpty(state.pendingSettingMap) then
        if state.sentSettingsRevision > watcherRevision then
            -- What the watcher still announces must not undo a change it has not taken yet.
            return
        end
        state.pendingSettingMap = {}
        writeSettingsFile()
    end

    for _, definition in ipairs(SETTING_DEFINITIONS) do
        showOnOptionsPage(definition, toSettingValue(definition, valueMap[definition.key]))
    end

    if state.isSettingsAnswerAwaited then
        state.isSettingsAnswerAwaited = false
        showNotice(describeSettings(valueMap), false, true)
    end

    if valueMap[SAVE_GAME_KEY] == FALSE_VALUE and not state.hasTurnedGameSavesOn then
        state.hasTurnedGameSavesOn = true
        state.pendingSettingMap[SAVE_GAME_KEY] = true
        raiseSettingsRevision(getTimestampMs())
        writeSettingsFile()
    end
end

local function warnWhenSettingsAreNotTaken(nowMs)
    if not state.isSettingsAnswerAwaited or state.wasSettingsDelayWarned then
        return
    end
    if nowMs - state.settingsSentAtMs < SETTINGS_ANSWER_TIMEOUT_MS then
        return
    end
    state.wasSettingsDelayWarned = true
    showNotice(SETTINGS_NOT_TAKEN_TEXT, true, true)
end

local function performFullSave()
    if type(saveGame) ~= "function" then
        return RESULT_FAILED_NO_SAVE_FUNCTION
    end

    local startedMs = getTimestampMs()
    state.isSavingOnRequest = true
    local succeeded, problem = pcall(saveGame)
    state.isSavingOnRequest = false
    local finishedMs = getTimestampMs()

    if not succeeded then
        return RESULT_FAILED_PREFIX .. toSingleLine(problem)
    end

    noteFullSave(finishedMs, true, finishedMs - startedMs)
    return RESULT_SAVED
end

local function findLongestRecentFrameMs()
    local longestMs = 0
    for _, frameMs in ipairs(state.frames.recentLongestMs) do
        longestMs = math.max(longestMs, frameMs)
    end
    return longestMs
end

-- Must be called first thing in every frame.
local function noteFrame(nowMs)
    local frames = state.frames
    local watch = frames.watch

    if frames.lastTickMs > 0 and nowMs >= frames.lastTickMs then
        local frameMs = nowMs - frames.lastTickMs
        frames.longestThisSecondMs = math.max(frames.longestThisSecondMs, frameMs)
        if watch then
            watch.longestDuringMs = math.max(watch.longestDuringMs, frameMs)
        end
    end
    frames.lastTickMs = nowMs

    if nowMs < frames.secondStartedMs or nowMs - frames.secondStartedMs >= LIVE_SAVE.MILLISECONDS_PER_SECOND then
        table.insert(frames.recentLongestMs, 1, frames.longestThisSecondMs)
        frames.recentLongestMs[LIVE_SAVE.FRAME_BASELINE_SECOND_COUNT + 1] = nil
        frames.longestThisSecondMs = 0
        frames.secondStartedMs = nowMs
    end

    if not watch or not watch.untilMs or nowMs < watch.untilMs then
        return
    end
    frames.watch = nil
    local lastLiveSave = state.lastLiveSave
    if lastLiveSave and lastLiveSave.requestId == watch.requestId then
        lastLiveSave.longestFrameBeforeMs = watch.longestBeforeMs
        lastLiveSave.longestFrameDuringMs = watch.longestDuringMs
        if state.isActive then
            writeReport()
        end
    end
end

-- A list of this script's own, since the game's set changes between the frames that write the cars.
local function listLoadedVehicles()
    local vehicles = {}
    local iterator = getCell():getVehicles():iterator()
    while iterator:hasNext() do
        vehicles[#vehicles + 1] = iterator:next()
    end
    return vehicles
end

-- With nobody getting out, exit only writes the car to the game's database.
local function writeVehicle(vehicle)
    -- Writing a car that has left the world would bring it back.
    if vehicle:isRemovedFromWorld() then
        return
    end
    vehicle:exit(nil)
end

-- A car that fails does not keep the others from being written.
local function writeVehicles(vehicles, firstIndex)
    local problem = nil
    for index = firstIndex, math.min(firstIndex + LIVE_SAVE.VEHICLES_PER_PART - 1, #vehicles) do
        local succeeded, vehicleProblem = pcall(writeVehicle, vehicles[index])
        if not succeeded then
            problem = vehicleProblem
        end
    end
    if problem ~= nil then
        error(problem)
    end
end

local function listLiveSaveParts(player)
    local parts = {}

    -- The background save leaves parked cars out, so they are written first and are on disk before it is done.
    local isListed, vehiclesOrProblem = pcall(listLoadedVehicles)
    if isListed then
        for firstIndex = 1, #vehiclesOrProblem, LIVE_SAVE.VEHICLES_PER_PART do
            parts[#parts + 1] = {
                name = LIVE_SAVE.PART_VEHICLES,
                run = function() writeVehicles(vehiclesOrProblem, firstIndex) end,
            }
        end
    else
        parts[#parts + 1] = { name = LIVE_SAVE.PART_VEHICLES, run = function() error(vehiclesOrProblem) end }
    end

    local systemCount = tryGet(function() return SGlobalObjects.getSystemCount() end, 0)

    for systemIndex = 0, systemCount - 1 do
        local systemName = tryGet(function() return SGlobalObjects.getSystemByIndex(systemIndex):getName() end, nil)
        parts[#parts + 1] = {
            name = toSingleLine(systemName or (LIVE_SAVE.PART_GLOBAL_OBJECTS .. toWholeNumberText(systemIndex))),
            run = function() SGlobalObjects.getSystemByIndex(systemIndex):save() end,
        }
    end
    parts[#parts + 1] = { name = LIVE_SAVE.PART_RADIO, run = function() ZomboidRadio.getInstance():Save() end }
    parts[#parts + 1] = { name = LIVE_SAVE.PART_FISHING, run = function() FishSchoolManager.getInstance():save() end }
    parts[#parts + 1] = {
        name = LIVE_SAVE.PART_BACKGROUND_SAVE,
        run = function() player:getCurrentSquare():getChunk():flagForHotSave() end,
    }
    return parts
end

local function startLiveSave(requestId, player)
    state.liveSave = {
        requestId = requestId,
        parts = listLiveSaveParts(player),
        nextPartIndex = 1,
        startedMs = getTimestampMs(),
        longestPartMs = 0,
        longestPartName = "",
        failedPartNames = {},
    }
    state.frames.watch = { requestId = requestId, longestBeforeMs = findLongestRecentFrameMs(), longestDuringMs = 0 }
end

local function finishLiveSave(liveSave)
    local finishedMs = getTimestampMs()
    local isBackgroundSaveAsked = true
    for _, partName in ipairs(liveSave.failedPartNames) do
        if partName == LIVE_SAVE.PART_BACKGROUND_SAVE then
            isBackgroundSaveAsked = false
        end
    end

    state.liveSave = nil
    state.lastLiveSave = {
        requestId = liveSave.requestId,
        finishedMs = finishedMs,
        durationMs = finishedMs - liveSave.startedMs,
        partCount = #liveSave.parts,
        longestPartName = liveSave.longestPartName,
        longestPartMs = liveSave.longestPartMs,
        failedPartNames = table.concat(liveSave.failedPartNames, LIVE_SAVE.PART_SEPARATOR),
    }
    local watch = state.frames.watch
    if watch and watch.requestId == liveSave.requestId then
        watch.untilMs = finishedMs + LIVE_SAVE.FRAME_WATCH_AFTER_MS
    end

    state.lastRequestId = liveSave.requestId
    state.lastRequestResult = isBackgroundSaveAsked and RESULT_SAVED_LIVE
        or RESULT_FAILED_PREFIX .. LIVE_SAVE.PART_BACKGROUND_SAVE
    writeReport()
end

local function continueLiveSave(liveSave)
    local part = liveSave.parts[liveSave.nextPartIndex]
    liveSave.nextPartIndex = liveSave.nextPartIndex + 1

    if part then
        local partStartedMs = getTimestampMs()
        local succeeded = pcall(part.run)
        local partMs = getTimestampMs() - partStartedMs

        if not succeeded then
            liveSave.failedPartNames[#liveSave.failedPartNames + 1] = part.name
        end
        if partMs > liveSave.longestPartMs or liveSave.longestPartName == "" then
            liveSave.longestPartMs = partMs
            liveSave.longestPartName = part.name
        end
    end

    if liveSave.nextPartIndex > #liveSave.parts then
        finishLiveSave(liveSave)
    end
end

-- Whatever goes wrong, the request is answered as failed, since the watcher waits for that answer.
local function advanceLiveSave()
    local liveSave = state.liveSave
    if not liveSave then
        return
    end
    if not state.isActive then
        state.liveSave = nil
        return
    end

    local succeeded, problem = pcall(continueLiveSave, liveSave)
    if not succeeded and state.lastRequestId ~= liveSave.requestId then
        state.liveSave = nil
        state.lastRequestId = liveSave.requestId
        state.lastRequestResult = RESULT_FAILED_PREFIX .. toSingleLine(problem)
        writeReport()
    end
end

local function startIndicator(nowMs)
    if state.isWatcherOutdated or not state.showNotices then
        return
    end
    local indicator = state.indicator
    if indicator and not indicator.madeAtMs then
        return
    end
    state.indicator = { startedAtMs = nowMs, madeAtMs = nil }
end

local function finishIndicator(nowMs)
    local indicator = state.indicator
    if not indicator or indicator.madeAtMs then
        indicator = { startedAtMs = nowMs, madeAtMs = nil }
        state.indicator = indicator
    end
    indicator.madeAtMs = nowMs
end

-- A paused game never finishes a live save, so what the player asks for there is always the full save.
local function isAskedForInPause()
    local command = state.command
    return state.isGamePaused and command ~= nil and command.kind == COMMAND.BACKUP_NOW and not command.isHandled
end

local function answerRequest(requestId)
    local player = tryGet(getPlayer, nil)
    local result

    if not player then
        result = RESULT_SKIPPED_NO_PLAYER
    elseif readPlayerState(player) == PLAYER_STATE_DEAD then
        result = RESULT_SKIPPED_DEAD
    elseif isAskedForInPause() or isFullSaveWelcome(player, getTimestampMs()) then
        startIndicator(getTimestampMs())
        result = performFullSave()
    else
        -- Answered by the live save's last part, a few frames from now.
        startIndicator(getTimestampMs())
        startLiveSave(requestId, player)
        return
    end

    state.lastRequestId = requestId
    state.lastRequestResult = result
    writeReport()
end

local function handleRequest(valueMap, nowMs)
    -- A new request waits until the live save under way has answered the one before.
    if state.liveSave or state.firstPicture then
        return
    end

    local requestId = readNumber(valueMap, "requestId") or 0
    if requestId == 0 or requestId == state.lastSeenRequestId then
        return
    end
    state.lastSeenRequestId = requestId

    local requestedMs = readNumber(valueMap, "requestUnixMs") or 0
    if nowMs - requestedMs > REQUEST_MAXIMUM_AGE_MS then
        return
    end
    answerRequest(requestId)
end

local function handleNotice(valueMap, nowMs)
    local noticeId = readNumber(valueMap, "noticeId") or 0
    if noticeId == 0 or noticeId == state.shownNoticeId then
        return
    end
    state.shownNoticeId = noticeId

    local noticeKind = valueMap.noticeKind
    local isWarning = noticeKind == NOTICE_KIND_WARNING
    local noticeText = valueMap.noticeText or ""
    if isWarning then
        state.indicator = nil
    end
    -- A warning is shown even with the routine lines turned off, since progress can be lost.
    if noticeText == "" or not (isWarning or state.showNotices) then
        return
    end
    if noticeKind == NOTICE_KIND_BACKUP then
        finishIndicator(nowMs)
        return
    end
    -- A routine line must not hide the answer to what the player just did on the options page.
    if not isWarning and isAnswerToPlayerVisible() then
        return
    end
    showNotice(noticeText, isWarning)
end

local function readLoadedSaveKey()
    if not state.isActive then
        return nil
    end
    local gameMode = tryGet(readGameMode, "")
    local saveName = tryGet(function() return getWorld():getWorld() end, "")
    if gameMode == "" or saveName == "" then
        return nil
    end
    return gameMode .. "/" .. saveName
end

local function splitSaveKey(saveKey)
    local separatorIndex = string.find(saveKey, "/", 1, true)
    if not separatorIndex or separatorIndex == 1 or separatorIndex == #saveKey then
        return nil
    end
    return string.sub(saveKey, 1, separatorIndex - 1), string.sub(saveKey, separatorIndex + 1)
end

-- Returns false when the file is missing or half written.
local function readBackupList()
    local valueMap = readValues(BACKUPS_FILE_NAME)
    if not valueMap then
        return false
    end

    local saves = {}
    local saveMap = {}
    local backupCount = readNumber(valueMap, "count") or 0

    -- ModMessages.cs writes the backups of each save together, newest first.
    for entryNumber = 1, backupCount do
        local prefix = toWholeNumberText(entryNumber) .. "."
        local saveKey = valueMap[prefix .. "save"]
        local file = valueMap[prefix .. "file"]

        if saveKey and file then
            local mapKey = string.lower(saveKey)
            local save = saveMap[mapKey]
            if not save then
                save = {
                    key = saveKey,
                    backups = {},
                    absence = valueMap[prefix .. "saveState"],
                    backupsDeletedUnixMs = readNumber(valueMap, prefix .. "backupsDeletedUnixMs") or 0,
                }
                saveMap[mapKey] = save
                saves[#saves + 1] = save
            end
            local picture = valueMap[prefix .. "picture"] or ""
            -- The folder is open to every mod, so a picture name the watcher would not give is dropped.
            if not string.find(picture, PICTURES.FILE_NAME_PATTERN) then
                picture = ""
            end
            local characterName, facts = splitFacts(valueMap[prefix .. "characterName"] or "")
            local playerState = valueMap[prefix .. "playerState"] or ""
            local newerBackup = save.backups[#save.backups]
            save.backups[#save.backups + 1] = {
                picture = picture,
                pictureUnixMs = picture ~= "" and readNumber(valueMap, prefix .. "pictureUnixMs") or 0,
                save = saveKey,
                file = file,
                unixMs = readNumber(valueMap, prefix .. "unixMs") or 0,
                timeText = valueMap[prefix .. "timeText"] or "",
                why = valueMap[prefix .. "why"] or "",
                completeness = valueMap[prefix .. "completeness"] or "",
                sizeBytes = readNumber(valueMap, prefix .. "sizeBytes") or 0,
                gameDateText = valueMap[prefix .. "gameDateText"] or "",
                characterName = characterName,
                facts = facts,
                playerState = playerState,
                infection = valueMap[prefix .. "infection"] or INFECTION.NONE,
                hasLaterDeath = newerBackup ~= nil and (newerBackup.hasLaterDeath or newerBackup.playerState == PLAYER_STATE_DEAD),
            }
        end
    end

    state.backupList = { revision = readNumber(valueMap, "revision") or 0, saves = saves, saveMap = saveMap }
    return true
end

local function followBackupList(valueMap)
    local announcedRevision = readNumber(valueMap, "backupsRevision") or 0
    if announcedRevision == 0 or announcedRevision == state.readBackupsRevision then
        return
    end
    if readBackupList() then
        state.readBackupsRevision = announcedRevision
    end
end

local function findSave(saveKey)
    return saveKey and state.backupList.saveMap[string.lower(saveKey)] or nil
end

local function findBackups(saveKey)
    if not saveKey then
        return {}
    end
    local save = findSave(saveKey)
    if save then
        return save.backups
    end

    -- A game update can change the spelling of a game mode, so a save name that only one save has still finds it.
    local _, saveName = splitSaveKey(saveKey)
    local match = nil
    for _, candidate in ipairs(state.backupList.saves) do
        local _, candidateName = splitSaveKey(candidate.key)
        if saveName and candidateName and string.lower(candidateName) == string.lower(saveName) then
            if match then
                return {}
            end
            match = candidate
        end
    end
    return match and match.backups or {}
end

-- An infected character dies again, so the newest backup from before its infection comes first.
local function findBackupToGoBackTo(saveKey)
    local newestLivingBackup = nil
    for _, backup in ipairs(findBackups(saveKey)) do
        -- A backup from before the death holds a living character, whatever it says about itself.
        local isFromBeforeDeath = state.diedAtMs == 0 or backup.unixMs < state.diedAtMs
        if backup.playerState ~= PLAYER_STATE_DEAD and isFromBeforeDeath then
            newestLivingBackup = newestLivingBackup or backup
            if backup.infection == INFECTION.NONE and backup.characterName == newestLivingBackup.characterName then
                return backup
            end
        end
    end
    return newestLivingBackup
end

local function describeAge(unixMs, nowMs)
    local minutes = math.floor((nowMs - unixMs) / MILLISECONDS_PER_MINUTE)
    if minutes < 1 then
        return TEXT.AGE_NOW
    end
    if minutes < MINUTES_PER_HOUR then
        return toWholeNumberText(minutes) .. TEXT.AGE_MINUTES
    end
    local hours = math.floor(minutes / MINUTES_PER_HOUR)
    if hours < HOURS_PER_DAY then
        return toWholeNumberText(hours) .. TEXT.AGE_HOURS
    end
    return toWholeNumberText(math.floor(hours / HOURS_PER_DAY)) .. TEXT.AGE_DAYS
end

local function parseVersion(text)
    local major, minor, patch = string.match(text or "", "^(%d+)%.(%d+)%.(%d+)$")
    if not major then
        return nil
    end
    return tonumber(major), tonumber(minor), tonumber(patch)
end

local function isOlderVersion(text, requiredText)
    local major, minor, patch = parseVersion(text)
    local requiredMajor, requiredMinor, requiredPatch = parseVersion(requiredText)
    if not major then
        -- A version that cannot be read counts as too old.
        return true
    end
    if major ~= requiredMajor then
        return major < requiredMajor
    end
    if minor ~= requiredMinor then
        return minor < requiredMinor
    end
    return patch < requiredPatch
end

local function rememberWatcherVersion(versionText)
    if versionText == state.judgedWatcherVersion then
        return
    end
    state.judgedWatcherVersion = versionText
    state.watcherVersion = versionText
    state.isWatcherOutdated = isOlderVersion(versionText, REQUIRED_WATCHER_VERSION)
    state.isReleaseNewer = state.releasedHelperVersion ~= nil and isOlderVersion(versionText, state.releasedHelperVersion)
end

local function isWatcherSilent(nowMs)
    return state.hasWatcherStopped or nowMs - state.lastHeartbeatMs > HEARTBEAT_MAXIMUM_AGE_MS
end

-- Without a game the watcher writes nothing, and the mod's first file wakes it up.
local function isFirstAnswerAwaited(nowMs)
    local waitedMs = nowMs - state.firstLookMs
    return not state.hasWatcherStopped and waitedMs >= 0 and waitedMs < FIRST_ANSWER_WAIT_MS
end

local function readHealth(nowMs)
    if not state.firstLookMs then
        return HEALTH.CHECKING
    end
    if not state.hasWatcherFile then
        return HEALTH.MISSING
    end
    if isWatcherSilent(nowMs) then
        return isFirstAnswerAwaited(nowMs) and HEALTH.CHECKING or HEALTH.STOPPED
    end
    if state.isWatcherOutdated then
        return HEALTH.OUTDATED
    end
    return HEALTH.PROTECTED
end

-- A line that only repeats itself keeps its time, so it can still grow old.
local function showStage(kind, stage, text, progressPercent)
    local activity = state.activity
    if activity and activity.kind == kind and activity.stage == stage and activity.text == text then
        activity.progressPercent = progressPercent
        return
    end
    state.activity = {
        kind = kind,
        stage = stage,
        text = text,
        isWarning = stage == STAGE.FAILED,
        changedAtMs = getTimestampMs(),
        progressPercent = progressPercent,
    }
end

local function writeCommandFile()
    local command = state.command

    writeLines(COMMAND_FILE_NAME, {
        "protocol=" .. PROTOCOL_VERSION,
        "commandId=" .. toWholeNumberText(command.id),
        "command=" .. command.kind,
        "save=" .. toSingleLine(command.save),
        "backupFile=" .. toSingleLine(command.backupFile),
        "reloadAfterRestore=" .. (command.reloadAfterRestore and TRUE_VALUE or FALSE_VALUE),
        "handled=" .. (command.isHandled and TRUE_VALUE or FALSE_VALUE),
        TERMINATOR_KEY .. "=" .. TERMINATOR_VALUE,
    })
end

local function restoreCommand()
    local valueMap = readValues(COMMAND_FILE_NAME)
    local commandId = valueMap and (readNumber(valueMap, "commandId") or 0) or 0
    if commandId <= 0 then
        return
    end

    state.command = {
        id = commandId,
        kind = valueMap.command or "",
        save = valueMap.save or "",
        backupFile = valueMap.backupFile or "",
        reloadAfterRestore = valueMap.reloadAfterRestore == TRUE_VALUE,
        isHandled = valueMap.handled == TRUE_VALUE,
    }
end

local function isBusy()
    return state.command ~= nil and not state.command.isHandled
end

local function readCommandLines(kind)
    return COMMAND_LINE_MAP[kind] or COMMAND_LINE_MAP[COMMAND.BACKUP_NOW]
end

-- Returns whether the command was left, and why not when it was not.
local function sendCommand(kind, saveKey, backupFile, reloadAfterRestore)
    if isBusy() then
        return false, TEXT.BUSY
    end

    local previousCommandId = state.command and state.command.id or 0
    state.command = {
        -- Higher than every number either side has used, so the watcher cannot take the command for an old one.
        id = math.max(getTimestampMs(), math.max(previousCommandId, state.answeredCommandId) + 1),
        kind = kind,
        save = saveKey,
        backupFile = backupFile or "",
        reloadAfterRestore = reloadAfterRestore == true,
        isHandled = false,
    }
    state.hasLeftForRestore = false

    writeCommandFile()
    showStage(kind, STAGE.SENT, readCommandLines(kind).sent)
    return true
end

-- BetterSavesRating.lua sets BetterSaves.onOutcome.
local function tellOutcome(outcome)
    if BetterSaves.onOutcome then
        runGuarded("noting how a backup or a go-back went", BetterSaves.onOutcome, outcome)
    end
end

local function isBackupOrRestore(command)
    return command.kind == COMMAND.BACKUP_NOW or command.kind == COMMAND.RESTORE
end

local function finishCommand(stage, text)
    local command = state.command
    command.isHandled = true
    writeCommandFile()
    showStage(command.kind, stage, text)

    if isBackupOrRestore(command) then
        tellOutcome({
            hasWorked = stage == STAGE.DONE,
            unixMs = getTimestampMs(),
            goBack = command.kind == COMMAND.RESTORE and { save = command.save, askedUnixMs = command.id } or nil,
        })
    end
end

local function leaveForMainMenu()
    state.hasLeftForRestore = true

    -- Each call is tried by itself, so one that a game update took away does not stop the rest.
    pcall(function() setGameSpeed(1) end)
    pcall(function() pauseSoundAndMusic() end)
    pcall(function() setShowPausedMessage(true) end)

    -- Not quit(), since that closes the whole game once the character is dead.
    local hasLeft = pcall(function() getCore():exitToMenu() end)
    showStage(COMMAND.RESTORE, STAGE.LEAVING, hasLeft and TEXT.RESTORE_LEAVING or TEXT.RESTORE_LEAVE_YOURSELF)
end

local function isMainMenuIdle()
    if state.isActive or MainScreen == nil or type(MainScreen.continueLatestSave) ~= "function" then
        return false
    end
    return tryGet(function()
        local mainScreen = MainScreen.instance
        return mainScreen ~= nil and mainScreen.inGame ~= true and mainScreen.bottomPanel:isVisible() == true
    end, false)
end

local function loadSave(saveKey)
    local gameMode, saveName = splitSaveKey(saveKey)
    if not gameMode then
        return false
    end
    return pcall(function() MainScreen.continueLatestSave(gameMode, saveName) end)
end

local function completeRestore(command, nowMs)
    local isLoadedAgain = command.reloadAfterRestore
        and nowMs - command.id <= RESTORE_RELOAD_MAXIMUM_AGE_MS
        and isMainMenuIdle()

    -- Marked as dealt with before the save is loaded, since the scripts loaded anew must not finish it again.
    finishCommand(STAGE.DONE, isLoadedAgain and TEXT.RESTORE_LOADING or TEXT.RESTORE_DONE)

    if isLoadedAgain then
        if loadSave(command.save) then
            state.activity.isLoadingSave = true
        else
            showStage(COMMAND.RESTORE, STAGE.DONE, TEXT.RESTORE_DONE)
        end
    elseif state.isActive then
        showNotice(TEXT.RESTORE_NOTICE, false)
    end
end

local function rememberWatcherAnswer(valueMap, nowMs)
    local answer = state.watcherAnswer
    answer.isKnown = true
    answer.commandId = readNumber(valueMap, "commandId") or 0
    answer.commandState = valueMap.commandState or ""
    answer.commandText = valueMap.commandText or ""
    answer.deadlineMs = readNumber(valueMap, "commandDeadlineUnixMs") or 0
    answer.progressPercent = readNumber(valueMap, "commandProgress")

    answer.isBusy = valueMap.busy == TRUE_VALUE
    if answer.isBusy then
        state.watcherBusySeenAtMs = nowMs
    end
end

local function readWatcherSilenceMs(nowMs)
    if state.hasWatcherStopped then
        return math.huge
    end
    if state.lastHeartbeatMs > 0 then
        return nowMs - state.lastHeartbeatMs
    end
    return nowMs - state.loadedAtMs
end

local function waitForCommandToBeTaken(command, nowMs)
    if nowMs - command.id <= COMMAND_WAIT.ANSWER_MS then
        return
    end

    local isWatcherAlive = state.hasWatcherFile and readWatcherSilenceMs(nowMs) <= COMMAND_WAIT.SILENCE_MS

    -- The scripts may have loaded anew in the middle of a command, so a live watcher is waited for.
    if isWatcherAlive and not state.watcherAnswer.isKnown then
        return
    end

    local isWatcherBusy = state.watcherBusySeenAtMs > 0 and nowMs - state.watcherBusySeenAtMs <= COMMAND_WAIT.AFTER_BUSY_MS

    if not isWatcherAlive or not isWatcherBusy then
        finishCommand(STAGE.FAILED, TEXT.NOT_ANSWERING)
    elseif nowMs - command.id > COMMAND_WAIT.BUSY_MS then
        finishCommand(STAGE.FAILED, TEXT.BUSY_TOO_LONG)
    else
        showStage(command.kind, STAGE.SENT, TEXT.WAITING_FOR_BUSY)
    end
end

local function followReadyRestore(command, nowMs)
    local deadlineMs = state.watcherAnswer.deadlineMs
    local giveUpAtMs = deadlineMs > 0 and deadlineMs + COMMAND_WAIT.DEADLINE_MARGIN_MS or command.id + COMMAND_WAIT.RESTORE_MS

    if nowMs > giveUpAtMs then
        finishCommand(STAGE.FAILED, TEXT.RESTORE_NOT_FINISHED)
    elseif not state.isActive then
        showStage(COMMAND.RESTORE, STAGE.LEAVING, TEXT.RESTORE_WAITING)
    elseif not state.hasLeftForRestore then
        leaveForMainMenu()
    end
end

local function followCommand(nowMs)
    local command = state.command
    if not command or command.isHandled then
        return
    end

    local answer = state.watcherAnswer
    if answer.commandId > state.answeredCommandId then
        state.answeredCommandId = answer.commandId
    end

    if not answer.isKnown or answer.commandId ~= command.id then
        waitForCommandToBeTaken(command, nowMs)
        return
    end

    local commandState = answer.commandState
    local isRestore = command.kind == COMMAND.RESTORE

    if commandState == COMMAND_STATE.DONE then
        if isRestore then
            completeRestore(command, nowMs)
        else
            finishCommand(STAGE.DONE, readCommandLines(command.kind).done)
        end
    elseif commandState == COMMAND_STATE.FAILED then
        finishCommand(STAGE.FAILED, answer.commandText ~= "" and answer.commandText or TEXT.COMMAND_FAILED)
    elseif readWatcherSilenceMs(nowMs) > COMMAND_WAIT.SILENCE_MS then
        finishCommand(STAGE.FAILED, readCommandLines(command.kind).cutOff or TEXT.STOPPED_WORKING)
    elseif commandState == COMMAND_STATE.READY then
        followReadyRestore(command, nowMs)
    elseif commandState == COMMAND_STATE.WORKING then
        if nowMs - command.id > COMMAND_WAIT.WORKING_MS then
            finishCommand(STAGE.FAILED, TEXT.WORKING_TOO_LONG)
        else
            showStage(command.kind, STAGE.WORKING, readCommandLines(command.kind).working, answer.progressPercent)
        end
    end
end

-- Runs outside a loaded save too, since the watcher makes the last backup of a session after the save is closed.
local function tellBackupOutcome(valueMap)
    local noticeId = readNumber(valueMap, "noticeId") or 0
    if noticeId == state.toldNoticeId then
        return
    end
    state.toldNoticeId = noticeId

    local noticeKind = valueMap.noticeKind
    if noticeKind == NOTICE_KIND_WARNING or noticeKind == NOTICE_KIND_BACKUP then
        -- The watcher numbers its notices by their time.
        tellOutcome({ hasWorked = noticeKind == NOTICE_KIND_BACKUP, unixMs = noticeId })
    end
end

local function pollWatcher(nowMs)
    local valueMap, isWatcherFileThere = readValues(WATCHER_FILE_NAME)
    state.firstLookMs = state.firstLookMs or nowMs
    state.hasWatcherFile = isWatcherFileThere

    if not state.hasReadRelease then
        state.hasReadRelease = true
        runGuarded("telling the helper which version this mod was released with", passOnRelease)
    end

    if valueMap then
        rememberWatcherVersion(valueMap.watcherVersion or "")
        state.helperUpdateState = valueMap.updateState or ""
        state.isHelperUpdatedByHand = valueMap[UPDATE_KEY] == FALSE_VALUE
        rememberWatcherAnswer(valueMap, nowMs)
        state.hasWatcherStopped = valueMap.stopped == TRUE_VALUE
        state.lastHeartbeatMs = math.max(state.lastHeartbeatMs, readNumber(valueMap, "heartbeatUnixMs") or 0)

        -- These two run outside a loaded save too, since a window can show the settings and the backups anywhere.
        runGuarded("keeping the settings in step", syncSettings, valueMap)
        runGuarded("reading the list of backups", followBackupList, valueMap)
        tellBackupOutcome(valueMap)

        if state.isActive then
            handleNotice(valueMap, nowMs)
            handleRequest(valueMap, nowMs)
        end
    end

    runGuarded("following the last command", followCommand, nowMs)
    warnWhenSettingsAreNotTaken(nowMs)
end

-- Runs before every look at the watcher's file, so a request is answered by what holds right now.
local function followFullSaveMoment(nowMs)
    if tryGet(readIsPausedForFullSave, false) then
        if state.pausedSinceMs == 0 or nowMs < state.pausedSinceMs then
            state.pausedSinceMs = nowMs
        end
    else
        state.pausedSinceMs = 0
    end

    local isPaused = tryGet(isGamePaused, false)
    local isWelcome = isFullSaveWelcome(tryGet(getPlayer, nil), nowMs)
    if isPaused ~= state.isGamePaused or isWelcome ~= state.isFullSaveWelcome then
        state.isGamePaused = isPaused
        state.isFullSaveWelcome = isWelcome
        writeReport()
    end
end

-- The game makes the picture of a save only in its full save, so a new game has none yet.
local function isPictureMissing()
    local saveKey = readLoadedSaveKey()
    return saveKey ~= nil and not fileExists(string.format(SAVE_PICTURE_PATH, getMyDocumentFolder(), saveKey))
end

local function planFirstPicture()
    state.firstPicture = tryGet(isPictureMissing, false) and { firstFrameMs = nil } or nil
end

local function advanceFirstPicture(nowMs)
    local firstPicture = state.firstPicture
    if not state.isActive or not firstPicture then
        return
    end
    firstPicture.firstFrameMs = firstPicture.firstFrameMs or nowMs
    -- A clock set back must not hold back the picture until the old time comes round again.
    if math.abs(nowMs - firstPicture.firstFrameMs) < FULL_SAVE.FIRST_PICTURE_DELAY_MS then
        return
    end
    state.firstPicture = nil
    -- Not asked as the game starts, when the watcher may be writing its file and nothing can be read.
    if not isWatcherSilent(nowMs) then
        performFullSave()
        writeReport()
    end
end

local function onTick()
    local nowMs = getTimestampMs()
    noteFrame(nowMs)
    followPlayerState()
    advanceFirstPicture(nowMs)

    -- Runs before the polling, so the frame that took a request does not also write the first part.
    advanceLiveSave()

    -- A clock set back must not stop the polling until the old time comes round again.
    if nowMs < state.lastPollMs then
        state.lastPollMs = nowMs
        state.lastReportMs = nowMs
    end

    if nowMs - state.lastPollMs >= WATCHER_POLL_INTERVAL_MS then
        -- After a sleep of the computer the watcher needs time for an answer, as at the start.
        if nowMs - state.lastPollMs > FIRST_ANSWER_WAIT_MS then
            state.firstLookMs = nil
        end
        state.lastPollMs = nowMs
        if state.isActive then
            followFullSaveMoment(nowMs)
            INFECTION.follow()
        end
        pollWatcher(nowMs)
    end

    if state.isActive and nowMs - state.lastReportMs >= REPORT_INTERVAL_MS then
        writeReport()
    end
end

-- The game raises this only in the main menu, where no save is loaded whatever was loaded before.
local function onFrontEndTick()
    state.isActive = false
    onTick()
end

local function onGameStart()
    if isClient() or isServer() then
        state.isActive = false
        return
    end

    local nowMs = getTimestampMs()
    state.isActive = true
    state.sessionId = "session-" .. toWholeNumberText(nowMs)
    state.lastPollMs = nowMs
    state.lastRequestId = 0
    state.lastRequestResult = ""
    -- The save was just read whole from disk, so it counts as written in full.
    noteFullSave(0, false, 0)
    state.pausedSinceMs = 0
    state.isGamePaused = false
    state.liveSave = nil
    state.lastLiveSave = nil
    state.frames.watch = nil
    state.notice = nil
    state.indicator = nil
    state.diedAtMs = 0
    if state.activity and state.activity.isLoadingSave then
        showStage(COMMAND.RESTORE, STAGE.DONE, TEXT.RESTORE_DONE)
    end

    -- The watcher's file was written for an earlier session, so its notice is not shown again.
    local valueMap = readValues(WATCHER_FILE_NAME)
    state.lastHeartbeatMs = valueMap and (readNumber(valueMap, "heartbeatUnixMs") or 0) or 0
    state.hasWatcherStopped = valueMap ~= nil and valueMap.stopped == TRUE_VALUE
    state.shownNoticeId = valueMap and (readNumber(valueMap, "noticeId") or 0) or 0
    state.lastSeenRequestId = 0
    planFirstPicture()

    writeReport()

    if valueMap then
        runGuarded("keeping the settings in step", syncSettings, valueMap)
        handleRequest(valueMap, nowMs)
    end
end

local function onPostSave()
    if not state.isActive or state.isSavingOnRequest then
        return
    end
    noteFullSave(getTimestampMs(), false, 0)
    writeReport()
end

local function drawNotice()
    local notice = state.notice
    if not notice then
        return
    end

    local elapsedMs = getTimestampMs() - notice.shownAtMs
    if elapsedMs < 0 or elapsedMs >= notice.visibleMs then
        state.notice = nil
        return
    end

    local remainingMs = notice.visibleMs - elapsedMs
    local alpha = remainingMs < NOTICE_FADE_MS and remainingMs / NOTICE_FADE_MS or 1
    local color = notice.isWarning and WARNING_COLOR or INFO_COLOR

    -- Drawing must never raise an error on every frame, whatever a game update changes about fonts or text.
    pcall(function()
        local core = getCore()
        getTextManager():DrawStringCentre(
            UIFont.Small,
            core:getScreenWidth() / 2,
            core:getScreenHeight() * NOTICE_TOP_FRACTION_OF_SCREEN,
            notice.text,
            color.red, color.green, color.blue, alpha)
    end)
end

local function blendPose(fromPose, toPose, share)
    return fromPose.degrees + (toPose.degrees - fromPose.degrees) * share,
        fromPose.width + (toPose.width - fromPose.width) * share,
        fromPose.height + (toPose.height - fromPose.height) * share
end

local function readPushPose(pushMs)
    if pushMs < INDICATOR.SQUASH_MS then
        local share = pushMs / INDICATOR.SQUASH_MS
        return blendPose(INDICATOR.UPRIGHT, INDICATOR.SQUASHED, share * share * (3 - 2 * share))
    end
    local springEndMs = INDICATOR.SQUASH_MS + INDICATOR.SPRING_MS
    if pushMs < springEndMs then
        return blendPose(INDICATOR.SQUASHED, INDICATOR.SPRUNG, (pushMs - INDICATOR.SQUASH_MS) / INDICATOR.SPRING_MS)
    end
    local share = (pushMs - springEndMs) / (INDICATOR.PUSH_MS - springEndMs)
    return blendPose(INDICATOR.SPRUNG, INDICATOR.UPRIGHT, 1 - (1 - share) * (1 - share))
end

local function readHopPose(restingMs)
    local upright = INDICATOR.UPRIGHT
    if restingMs < INDICATOR.HOP_MS then
        return upright.degrees, upright.width, upright.height, INDICATOR.HOP_HEIGHT * math.sin(math.pi * restingMs / INDICATOR.HOP_MS)
    end
    local landingMs = restingMs - INDICATOR.HOP_MS
    if landingMs < INDICATOR.LANDING_MS then
        local degrees, width, height = blendPose(upright, INDICATOR.LANDED, math.sin(math.pi * landingMs / INDICATOR.LANDING_MS))
        return degrees, width, height, 0
    end
    return upright.degrees, upright.width, upright.height, 0
end

local function readIndicatorMoment(indicator, nowMs)
    local elapsedMs = nowMs - indicator.startedAtMs
    if elapsedMs < 0 then
        return nil
    end

    local packUntilMs = math.huge
    if indicator.madeAtMs then
        local packedMs = math.max(INDICATOR.MINIMUM_MS, indicator.madeAtMs - indicator.startedAtMs)
        packUntilMs = math.ceil(packedMs / INDICATOR.PUSH_MS) * INDICATOR.PUSH_MS
    elseif elapsedMs > INDICATOR.GIVE_UP_MS then
        return nil
    end

    local alpha = math.min(1, elapsedMs / INDICATOR.FADE_IN_MS)
    local restingMs = elapsedMs - packUntilMs
    if restingMs >= INDICATOR.DONE_MS + INDICATOR.FADE_OUT_MS then
        return nil
    elseif restingMs > INDICATOR.DONE_MS then
        alpha = 1 - (restingMs - INDICATOR.DONE_MS) / INDICATOR.FADE_OUT_MS
    end
    return elapsedMs, packUntilMs, alpha
end

local PIVOT_X_SHARE = (INDICATOR.VISIBLE_LEFT_SHARE + INDICATOR.VISIBLE_RIGHT_SHARE) / 2

-- The same table serves every frame, so it must not be kept.
local indicatorPlace = { width = 0, height = 0, pivotX = 0, pivotY = 0 }

local function placeIndicator(picture, visibleHeight, groundY, rightX)
    local pictureHeight = picture:getHeight()
    local scale = visibleHeight / ((INDICATOR.VISIBLE_BOTTOM_SHARE - INDICATOR.VISIBLE_TOP_SHARE) * pictureHeight)
    indicatorPlace.width = picture:getWidth() * scale
    indicatorPlace.height = pictureHeight * scale
    indicatorPlace.pivotX = rightX - (INDICATOR.VISIBLE_RIGHT_SHARE - PIVOT_X_SHARE) * indicatorPlace.width
    indicatorPlace.pivotY = groundY
    return indicatorPlace
end

local function readMoodleSize()
    local core = getCore()
    local option = core:getOptionMoodleSize()
    if option == INDICATOR.MOODLE_SIZE_SCALES_WITH_TEXT then
        option = core:getOptionFontSizeReal()
    end
    return INDICATOR.MOODLE_SIZES[option] or INDICATOR.MOODLE_SIZES[1]
end

-- The same table serves every frame, so it must not be kept.
local indicatorPose = { cosine = 1, sine = 0, width = 1, height = 1, lift = 0 }

local function setIndicatorPose(degrees, width, height, lift)
    local radians = math.rad(degrees)
    indicatorPose.cosine = math.cos(radians)
    indicatorPose.sine = math.sin(radians)
    indicatorPose.width = width
    indicatorPose.height = height
    indicatorPose.lift = lift
    return indicatorPose
end

local SQUASHED_POSE = {
    cosine = math.cos(math.rad(INDICATOR.SQUASHED.degrees)),
    sine = math.sin(math.rad(INDICATOR.SQUASHED.degrees)),
    width = INDICATOR.SQUASHED.width,
    height = INDICATOR.SQUASHED.height,
    lift = 0,
}

local function locateOnPicture(place, pose, xShare, yShare)
    local offsetX = (xShare - PIVOT_X_SHARE) * place.width * pose.width
    local offsetY = (yShare - INDICATOR.VISIBLE_BOTTOM_SHARE) * place.height * pose.height
    return place.pivotX + offsetX * pose.cosine - offsetY * pose.sine,
        place.pivotY + offsetX * pose.sine + offsetY * pose.cosine - pose.lift
end

local function drawPosedPicture(picture, place, pose, alpha)
    local topLeftX, topLeftY = locateOnPicture(place, pose, 0, 0)
    local topRightX, topRightY = locateOnPicture(place, pose, 1, 0)
    local bottomRightX, bottomRightY = locateOnPicture(place, pose, 1, 1)
    local bottomLeftX, bottomLeftY = locateOnPicture(place, pose, 0, 1)
    getRenderer():render(picture, topLeftX, topLeftY, topRightX, topRightY, bottomRightX, bottomRightY,
        bottomLeftX, bottomLeftY, 1, 1, 1, alpha, nil)
end

local function drawPuffs(place, elapsedMs, packUntilMs, alpha)
    local pushCount = math.floor((math.min(elapsedMs, packUntilMs) - INDICATOR.SQUASH_MS) / INDICATOR.PUSH_MS)
    if pushCount < 0 then
        return
    end
    local sincePushMs = elapsedMs - (pushCount * INDICATOR.PUSH_MS + INDICATOR.SQUASH_MS)
    if sincePushMs >= INDICATOR.PUFF_MS then
        return
    end

    local share = sincePushMs / INDICATOR.PUFF_MS
    local travel = INDICATOR.PUFF_START + INDICATOR.PUFF_TRAVEL * (1 - (1 - share) * (1 - share))
    local size = INDICATOR.PUFF_SIZE * (1 - share * INDICATOR.PUFF_SHRINK)
    local opacity = alpha * INDICATOR.PUFF_OPACITY * (1 - share * share)
    local color = INDICATOR.PUFF_COLOR
    local renderer = getRenderer()
    for flapIndex = 1, #INDICATOR.FLAPS do
        local flap = INDICATOR.FLAPS[flapIndex]
        local flapX, flapY = locateOnPicture(place, SQUASHED_POSE, flap.xShare, flap.yShare)
        for directionIndex = 1, #flap.directions do
            local direction = flap.directions[directionIndex]
            local x = flapX + direction[1] * travel
            local y = flapY + direction[2] * travel
            renderer:renderPoly(x, y - size, x + size, y, x, y + size, x - size, y, color.red, color.green, color.blue, opacity)
        end
    end
end

local function drawIndicatorLine(text, rightX, y, alpha)
    local textManager = getTextManager()
    textManager:DrawStringRight(UIFont.Small, rightX + INDICATOR.SHADOW_OFFSET, y + INDICATOR.SHADOW_OFFSET, text, 0, 0, 0, alpha)
    textManager:DrawStringRight(UIFont.Small, rightX, y, text, INFO_COLOR.red, INFO_COLOR.green, INFO_COLOR.blue, alpha)
end

local indicatorPicture = nil
local hasLookedForIndicatorPicture = false

local function findIndicatorPicture()
    if not hasLookedForIndicatorPicture then
        hasLookedForIndicatorPicture = true
        indicatorPicture = tryGet(function() return getTexture(INDICATOR.PICTURE_PATH) end, nil)
    end
    return indicatorPicture
end

local function readIndicatorHeight()
    return tryGet(readMoodleSize, getTextManager():getFontHeight(UIFont.Small) * INDICATOR.FALLBACK_HEIGHT_IN_LINES)
end

local function drawIndicatorAt(indicator, nowMs)
    local elapsedMs, packUntilMs, alpha = readIndicatorMoment(indicator, nowMs)
    if not elapsedMs then
        state.indicator = nil
        return
    end

    local isPacking = elapsedMs < packUntilMs
    local lineHeight = getTextManager():getFontHeight(UIFont.Small)
    local core = getCore()
    local groundY = core:getScreenHeight() - lineHeight - INDICATOR.GROUND_HEIGHT
    local rightX = core:getScreenWidth() - INDICATOR.RIGHT

    local picture = findIndicatorPicture()
    if not picture then
        drawIndicatorLine(isPacking and TEXT.BACKING_UP or TEXT.BACKED_UP, rightX, groundY - lineHeight, alpha)
        return
    end

    local place = placeIndicator(picture, readIndicatorHeight(), groundY, rightX)
    local degrees, width, height, lift
    if isPacking then
        degrees, width, height = readPushPose(elapsedMs % INDICATOR.PUSH_MS)
        lift = 0
    else
        degrees, width, height, lift = readHopPose(elapsedMs - packUntilMs)
    end
    drawPosedPicture(picture, place, setIndicatorPose(degrees, width, height, lift), alpha)
    drawPuffs(place, elapsedMs, packUntilMs, alpha)
end

local function drawIndicator()
    local indicator = state.indicator
    if indicator and not runGuarded("drawing Spiffo", drawIndicatorAt, indicator, getTimestampMs()) then
        -- What failed once would fail in every frame, so he waits for the next backup.
        state.indicator = nil
    end
end

local function registerOptions()
    local options = PZAPI.ModOptions:create(MOD_OPTIONS_ID, MOD_OPTIONS_TITLE)

    for _, definition in ipairs(SETTING_DEFINITIONS) do
        local option
        if definition.kind == SETTING_KIND_NUMBER then
            option = options:addSlider(definition.key, definition.label, definition.minimum, definition.maximum, definition.step, definition.fallback)
        else
            option = options:addTickBox(definition.key, definition.label, definition.fallback, definition.tooltip)
        end

        option.onChangeApply = function(_, newValue)
            runGuarded("noting a changed setting", function()
                state.unsentSettingMap[definition.key] = toSettingValue(definition, toSettingText(definition, newValue))
            end)
        end
        settingOptionMap[definition.key] = option
    end

    -- The game calls this after the onChangeApply of every changed control, so the change goes out whole.
    options.apply = function()
        runGuarded("sending the changed settings", sendSettingsChange)
    end

    -- The game glues the saved line of a setting it no longer knows to the line of another mod.
    options.dict[SAVE_GAME_KEY] = {}
end

BetterSaves.VERSION = MOD_VERSION
BetterSaves.REQUIRED_WATCHER_VERSION = REQUIRED_WATCHER_VERSION
BetterSaves.HEALTH = HEALTH
BetterSaves.STAGE = STAGE
BetterSaves.COMMAND = COMMAND
BetterSaves.TROUBLE = { DEAD = "dead", BITTEN = "bitten", INFECTED = "infected" }

BetterSaves.OFF_TITLE = "Better Saves is off"
BetterSaves.HOW_TO_START = START_ENTRY.HOW_TO_START

BetterSaves.runGuarded = runGuarded
BetterSaves.tryGet = tryGet
BetterSaves.toWholeNumberText = toWholeNumberText
BetterSaves.describeSeconds = describeSeconds
BetterSaves.readValues = readValues
BetterSaves.readNumber = readNumber

-- Takes lines of key=value, for BetterSaves.readValues to read back.
function BetterSaves.writeValues(fileName, lines)
    writeLines(fileName, { "protocol=" .. PROTOCOL_VERSION, table.concat(lines, "\n"), TERMINATOR_KEY .. "=" .. TERMINATOR_VALUE })
end

-- Returns what failed since the scripts were loaded, one line for each task and the oldest first.
function BetterSaves.getProblems()
    return state.problems
end

-- Returns the save the game has loaded as "GameMode/SaveName", or nil in the main menu and in multiplayer.
function BetterSaves.getLoadedSave()
    return readLoadedSaveKey()
end

-- Returns the played character's name as the backups spell it and whether it is dead, or nil outside a save.
function BetterSaves.getCharacter()
    local player = state.isActive and tryGet(getPlayer, nil) or nil
    if not player then
        return nil
    end
    local characterName = toSingleLine(tryGet(function() return readCharacterName(player) end, ""))
    characterName = string.gsub(characterName, "^%s+", "")
    characterName = string.gsub(characterName, "%s+$", "")
    return characterName, readPlayerState(player) == PLAYER_STATE_DEAD
end

-- Returns a list of { key, backups, absence, backupsDeletedUnixMs } for every save that has backups, with absence nil for a
-- save that is there and 0 for backups that stay.
function BetterSaves.getSaves()
    return state.backupList.saves
end

-- Returns what getSaves lists for exactly this save, or nil.
function BetterSaves.getSave(saveKey)
    return findSave(saveKey)
end

-- Returns the backups of a save, newest first, or an empty list.
function BetterSaves.getBackups(saveKey)
    return findBackups(saveKey)
end

function BetterSaves.getPicturePath(pictureFileName)
    local separator = getFileSeparator()
    return getMyDocumentFolder() .. separator .. PICTURES.LUA_DIRECTORY_NAME .. separator .. PICTURES.CHANNEL_DIRECTORY_NAME
        .. separator .. PICTURES.DIRECTORY_NAME .. separator .. pictureFileName
end

function BetterSaves.getBackupListRevision()
    return state.backupList.revision
end

function BetterSaves.findBackupToGoBackTo(saveKey)
    return findBackupToGoBackTo(saveKey)
end

-- A hidden infection stays a secret until the character has died.
function BetterSaves.findTrouble(backup)
    if backup.playerState == PLAYER_STATE_DEAD then
        return BetterSaves.TROUBLE.DEAD
    end
    if backup.infection == INFECTION.BITE then
        return BetterSaves.TROUBLE.BITTEN
    end
    local isDeathKnown = backup.hasLaterDeath or backup.unixMs < state.diedAtMs
    return backup.infection == INFECTION.HIDDEN and isDeathKnown and BetterSaves.TROUBLE.INFECTED or nil
end

function BetterSaves.describeAge(unixMs)
    return describeAge(unixMs, getTimestampMs())
end

-- Returns one of the words of BetterSaves.HEALTH, and the watcher's version when it named one.
function BetterSaves.getHealth()
    return readHealth(getTimestampMs()), state.watcherVersion
end

-- Returns nil for a helper from before the entry in the Start menu.
function BetterSaves.describeStart()
    return not isOlderVersion(state.watcherVersion, START_ENTRY.FIRST_WATCHER_VERSION) and START_ENTRY.HOW_TO_START or nil
end

function BetterSaves.warn(text)
    showNotice(text, true)
end

function BetterSaves.getReadyHelperVersion()
    if not state.isReleaseNewer or readHealth(getTimestampMs()) ~= HEALTH.PROTECTED then
        return nil
    end
    return state.releasedHelperVersion
end

-- Returns the word for how far the helper's update is, empty for none, and the version this mod was released with or nil.
function BetterSaves.getHelperUpdate()
    return state.helperUpdateState, state.releasedHelperVersion
end

function BetterSaves.isHelperUpdatedByHand()
    return state.isHelperUpdatedByHand
end

-- Returns the room above the game's version line that Spiffo needs while a backup is made.
function BetterSaves.getIndicatorRoom()
    return readIndicatorHeight() + INDICATOR.HOP_HEIGHT
end

function BetterSaves.isBusy()
    return isBusy()
end

function BetterSaves.isGoingBack()
    return isBusy() and state.command.kind == COMMAND.RESTORE
end

-- Returns the save and the backup of a restore asked for inside that save and still under way, or nil.
function BetterSaves.getGoBackFromSave()
    local command = state.command
    if command and not command.isHandled and command.kind == COMMAND.RESTORE and command.reloadAfterRestore then
        return command.save, command.backupFile
    end
    return nil
end

-- Returns { kind, stage, text, isWarning, changedAtMs, progressPercent, isLoadingSave } about the last command,
-- or nil once it is old news, with progressPercent from 0 to 100 or nil when the watcher cannot say how far it is.
function BetterSaves.getActivity()
    local activity = state.activity
    if not activity then
        return nil
    end
    if not isBusy() and getTimestampMs() - activity.changedAtMs > ACTIVITY_VISIBLE_MS then
        state.activity = nil
        return nil
    end
    return activity
end

function BetterSaves.backUpNow()
    local saveKey = readLoadedSaveKey()
    if not saveKey then
        return false, TEXT.NO_SAVE_LOADED
    end
    return sendCommand(COMMAND.BACKUP_NOW, saveKey, "", false)
end

function BetterSaves.restore(saveKey, backupFile)
    return sendCommand(COMMAND.RESTORE, saveKey, backupFile, state.isActive)
end

function BetterSaves.canOpenBackupFolder()
    return readHealth(getTimestampMs()) == HEALTH.PROTECTED
end

function BetterSaves.openBackupFolder(saveKey, backupFile)
    return sendCommand(COMMAND.OPEN_FOLDER, saveKey, backupFile, false)
end

-- The helper refuses this for a save that is still there.
function BetterSaves.deleteBackups(saveKey)
    return sendCommand(COMMAND.DELETE_BACKUPS, saveKey, "", false)
end

-- Several can be waiting, since the helper reads and empties the file only while it runs.
function BetterSaves.noteDeletedSave(saveKey)
    local valueMap = readValues(DELETED_SAVES_FILE_NAME) or {}
    local lines = {}
    local key = "1.save"
    while valueMap[key] do
        lines[#lines + 1] = key .. "=" .. valueMap[key]
        key = toWholeNumberText(#lines + 1) .. ".save"
    end
    lines[#lines + 1] = key .. "=" .. toSingleLine(saveKey)
    BetterSaves.writeValues(DELETED_SAVES_FILE_NAME, lines)
end

state.loadedAtMs = getTimestampMs()
runGuarded("reading the last command", restoreCommand)

-- A game without this options page, or with a changed one, must not stop the backups.
if PZAPI and PZAPI.ModOptions and PZAPI.ModOptions.create then
    runGuarded("putting the settings on the options page", registerOptions)
    runGuarded("reading the settings that wait for the watcher", restoreSentSettings)
end

Events.OnGameStart.Add(onGameStart)

-- The watcher must be answered while the game is paused too, which the ordinary tick is not raised for.
if Events.OnTickEvenPaused then
    Events.OnTickEvenPaused.Add(onTick)
else
    Events.OnTick.Add(onTick)
end

if Events.OnFETick then
    Events.OnFETick.Add(onFrontEndTick)
end

if Events.OnPostSave then
    Events.OnPostSave.Add(onPostSave)
end

if Events.OnPlayerDeath then
    Events.OnPlayerDeath.Add(followPlayerState)
end

if Events.OnPostUIDraw then
    Events.OnPostUIDraw.Add(drawNotice)
    Events.OnPostUIDraw.Add(drawIndicator)
end
