-- Players post the report where everyone can read it, so nothing in it may name the player, and it is in English for everyone.

require "BetterSaves/BetterSavesClient"

if not BetterSaves then
    return
end

-- Both files and every key read from them are also in ModProtocol.cs.
local WATCHER_FILE_NAME = "BetterSaves/watcher.txt"
local LOG_FILE_NAME = "BetterSaves/log.txt"
local PROBLEM_KEY = ".problem"
local LINE_KEY = ".line"
local FALSE_VALUE = "0"

local MOD_ID = "BetterSaves"
local BYTES_PER_MEGABYTE = 1048576

local LIMIT = { REPORT_LENGTH = 3000, MOD_PROBLEM_COUNT = 3, MOD_PROBLEM_LENGTH = 200 }

local TITLE = {
    MOD_PROBLEMS = "Errors of the mod",
    HELPER_PROBLEMS = "Last warnings and errors",
    LOG = "Last lines of the log",
}
local UNKNOWN = "unknown"

local HELPER_STATE = {
    [BetterSaves.HEALTH.PROTECTED] = "running",
    [BetterSaves.HEALTH.CHECKING] = "not seen yet",
    [BetterSaves.HEALTH.MISSING] = "missing",
    [BetterSaves.HEALTH.STOPPED] = "stopped",
    [BetterSaves.HEALTH.OUTDATED] = "too old",
}

local readNumber = BetterSaves.readNumber
local toWholeNumberText = BetterSaves.toWholeNumberText
local tryGet = BetterSaves.tryGet

-- The game's os.date tells the time in UTC, so it comes from the calendar.
local function readLocalTimeText()
    return SimpleDateFormat.new("yyyy-MM-dd HH:mm", Locale.ENGLISH):format(Calendar.getInstance():getTime())
end

local function describeVersions()
    local health, helperVersion = BetterSaves.getHealth()
    local gameVersion = tryGet(function() return getCore():getVersion() end, UNKNOWN)
    local helper = helperVersion == "" and "helper" or "helper " .. helperVersion
    return "Game " .. gameVersion .. ", mod " .. BetterSaves.VERSION .. ", " .. helper .. " (" .. HELPER_STATE[health] .. ")"
end

local function readModState(saveKey)
    if BetterSaves.getLoadedSave() then
        return "mod on"
    end
    local saveInfo = getSaveInfo((string.gsub(saveKey, "/", getFileSeparator())))
    if not saveInfo.saveName then
        return "no longer there"
    end
    if not saveInfo.activeMods then
        return "no list of mods"
    end
    return saveInfo.activeMods:isModActive(MOD_ID) and "mod on" or "mod off"
end

local function describeSave(saveKey)
    if not saveKey then
        return "No save"
    end
    return "Save " .. saveKey .. ", " .. tryGet(function() return readModState(saveKey) end, "mod " .. UNKNOWN)
end

local function describeDays(dayCount)
    if dayCount == 0 then
        return "none a day"
    end
    return "one a day for " .. toWholeNumberText(dayCount) .. (dayCount == 1 and " day" or " days")
end

local function describeSettings()
    local valueMap = BetterSaves.readValues(WATCHER_FILE_NAME) or {}
    local intervalSeconds = readNumber(valueMap, "backupIntervalSeconds")
    local newestCount = readNumber(valueMap, "maxBackupCount")
    local dayCount = readNumber(valueMap, "dailyBackupCount")
    if not (intervalSeconds and newestCount and dayCount) then
        return "Settings: " .. UNKNOWN
    end
    local intervalText = BetterSavesText.describeSeconds(intervalSeconds, BetterSavesText.ENGLISH)
    return "Settings: a backup every " .. intervalText .. ", the newest " .. toWholeNumberText(newestCount)
        .. ", " .. describeDays(dayCount)
        .. (valueMap.deleteBackupsOfDeletedGames == FALSE_VALUE and ", backups of deleted games kept" or "")
        .. (valueMap.startWithWindows == FALSE_VALUE and ", not started with Windows" or "")
        .. (valueMap.updateAutomatically == FALSE_VALUE and ", not updated by itself" or "")
end

local function describeLastBackup(saveKey)
    local backup = BetterSaves.getBackups(saveKey)[1]
    if not backup then
        return "Last backup: none"
    end
    local sizeText = string.format("%.1f MB", backup.sizeBytes / BYTES_PER_MEGABYTE)
    return "Last backup: " .. backup.timeText .. ", " .. backup.completeness .. " save, " .. sizeText
end

local function listNumbered(valueMap, key)
    local values = {}
    local value = valueMap["1" .. key]
    while value do
        values[#values + 1] = value
        value = valueMap[toWholeNumberText(#values + 1) .. key]
    end
    return values
end

local function listModProblems()
    local problems = BetterSaves.getProblems()
    local lines = {}
    for index = math.max(1, #problems - LIMIT.MOD_PROBLEM_COUNT + 1), #problems do
        local line = string.gsub(problems[index], "([Uu][Ss][Ee][Rr][Ss][\\/]+)[^\\/]+", "%1...")
        lines[#lines + 1] = string.sub(line, 1, LIMIT.MOD_PROBLEM_LENGTH)
    end
    return lines
end

local function toSection(title, lines)
    return "\n" .. title .. "\n" .. (#lines > 0 and table.concat(lines, "\n") or "none")
end

-- With nil for the save, the report is about none.
function BetterSaves.composeProblemReport(saveKey)
    local parts = {
        "Better Saves report, " .. tryGet(readLocalTimeText, "time " .. UNKNOWN),
        describeVersions(),
        describeSave(saveKey),
        describeSettings(),
        describeLastBackup(saveKey),
    }

    local modProblems = listModProblems()
    if #modProblems > 0 then
        parts[#parts + 1] = toSection(TITLE.MOD_PROBLEMS, modProblems)
    end

    local logMap = BetterSaves.readValues(LOG_FILE_NAME)
    if not logMap then
        parts[#parts + 1] = "\nThe helper's log could not be read."
        return table.concat(parts, "\n")
    end
    parts[#parts + 1] = toSection(TITLE.HELPER_PROBLEMS, listNumbered(logMap, PROBLEM_KEY))

    local textAboveLog = table.concat(parts, "\n") .. "\n"
    local logLines = listNumbered(logMap, LINE_KEY)
    while #logLines > 0 and #textAboveLog + #toSection(TITLE.LOG, logLines) > LIMIT.REPORT_LENGTH do
        table.remove(logLines, 1)
    end
    return textAboveLog .. toSection(TITLE.LOG, logLines)
end
