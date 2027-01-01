-- Every text that players read is here in English, and shared/Translate has the other languages under the same keys.

BetterSavesText = BetterSavesText or {}

local MOD_ID = "BetterSaves"
local KEY_START = "UI_BetterSaves_"

-- The scripts fill in %1 to %4. No text begins or ends with a space, since the scripts put two of them together.
local ENGLISH = {
    -- One of the names in PLURAL_FORM_MAP.
    PLURAL_RULE = "ENGLISH",
    DECIMAL_SIGN = ".",
    PERCENT = "%1%",
    LIST = "%1, %2",
    TITLE_AND_LINE = "%1. %2",

    MONTH_1 = "Jan", MONTH_2 = "Feb", MONTH_3 = "Mar", MONTH_4 = "Apr", MONTH_5 = "May", MONTH_6 = "Jun",
    MONTH_7 = "Jul", MONTH_8 = "Aug", MONTH_9 = "Sep", MONTH_10 = "Oct", MONTH_11 = "Nov", MONTH_12 = "Dec",
    -- The day, the month, the year and the time.
    GAME_DATE = "%1 %2 %3, %4",
    NO_GAME_DATE = "No in-game date",

    DAYS_ONE = "%1 day",
    DAYS = "%1 days",
    HOURS_ONE = "%1 hour",
    HOURS = "%1 hours",
    KILLS_ONE = "%1 kill",
    KILLS = "%1 kills",
    BACKUPS_ONE = "%1 backup",
    BACKUPS = "%1 backups",
    SIZE_MB = "%1 MB",
    SIZE_GB = "%1 GB",

    SPAN_SECONDS = "%1 s",
    SPAN_MINUTES = "%1 min",
    SPAN_HOURS = "%1 h",
    SPAN_DAYS_ONE = "%1 d",
    SPAN_DAYS = "%1 d",
    SPAN_BOTH = "%1 %2",
    AGE_NOW = "just now",
    AGE_MINUTES = "%1 min ago",
    AGE_HOURS = "%1 h ago",
    AGE_DAYS_ONE = "%1 d ago",
    AGE_DAYS = "%1 d ago",

    HEALTHY = "healthy",
    LITTLE_HURT = "a little hurt",
    INJURED = "injured",
    SEVERE_INJURIES = "severe injuries",
    CRITICAL_INJURIES = "critical injuries",
    DEAD = "dead",
    BITTEN = "bitten",
    INFECTED = "infected",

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

    SETTINGS_SENT = "Better Saves: sending the new settings...",
    SETTINGS_NOT_TAKEN = "Better Saves has NOT taken the new settings. They apply once it runs.",
    SETTINGS_SAVED = "Better Saves: settings saved. Backup every %1, keeping %2.",
    BACKUPS_ON = "Better Saves on: backup every %1, keeping %2.",

    OPTION_INTERVAL = "Seconds between backups",
    OPTION_NEWEST = "Newest backups kept per save",
    OPTION_DAILY = "Older real days with a backup each",
    OPTION_DELETED = "Delete backups of deleted games",
    OPTION_DELETED_HOVER = "30 days after you delete the game on the Load screen.",
    OPTION_SPIFFO = "Show Spiffo while a backup is made",
    OPTION_SPIFFO_HOVER = "Warnings always show.",
    OPTION_WINDOWS = "Start the helper with Windows",
    OPTION_WINDOWS_HOVER = "Off, open Better Saves - Start in the Windows Start menu before you play.",
    OPTION_UPDATE = "Update the helper automatically",
    OPTION_UPDATE_HOVER = "Off, Better Saves only tells you when a new version is available.",

    PAUSE_MENU_BUTTON = "Better Saves: backups",
    MAIN_MENU_BUTTON_SETUP = "Better Saves: finish setup",
    NEW_HELPER_BUTTON = "Better Saves: new helper",
    LOAD_SCREEN_BUTTON = "Backups",
    DEATH_BUTTON = "Go back to a backup",

    TITLE_FOR_SAVE = "Better Saves: backups of %1",
    BACK_UP_NOW = "Back up now",
    RESTORE = "Go back to this backup",
    OPEN_FOLDER = "Open folder",
    WORKSHOP_PAGE = "Workshop page",
    WORKSHOP_PAGE_HOVER = "Like the mod, ask for help, see what is new.",
    REPORT_PROBLEM = "Report a problem",
    REPORT_PROBLEM_HOVER = "Copies a report for you to paste.",
    -- The thread on Steam has this one English name for everyone.
    REPORT_COPIED = "Report copied. Paste it into the thread Report a problem.",
    REPORT_COPIED_FOR_GITHUB = "Report copied. Paste it on GitHub.",
    REPORT_NOT_COPIED = "The report could not be copied.",
    CLOSE = "Close",
    FINISH_SETUP = "Finish setup",
    INSTALL_AGAIN = "Install again",
    COPY_LINK = "Copy link",
    LINK_COPIED = "Link copied. Paste it into your browser.",
    LINK_NOT_COPIED = "Get the helper at %1",
    SWITCH_ON = "Switch on in all of them",
    SAVES_WITHOUT_MOD = "Better Saves is switched off in %1 of your saves.",
    SAVES_SWITCHED_ON = "Better Saves is switched on in %1 more of your saves.",
    NO_BACKUPS_OF_SAVE = "No backups of this save yet",
    NO_BACKUPS = "No backups yet",
    PICK_A_BACKUP = "Pick a backup on the left.",
    NO_PICTURE = "No picture",
    PICTURE_OLDER = "Picture %1 older",

    CONFIRM_RESTORE = "Go back to the backup from %1?",
    CONFIRM_KEPT = "Your save as it is now is kept as a backup.",
    CONFIRM_BROUGHT_BACK = "This brings the game back.",
    CONFIRM_DEAD = "The character is dead in this backup.",
    CONFIRM_BITTEN = "The character is bitten in this backup.",
    CONFIRM_INFECTED = "The character is infected in this backup.",
    CONFIRM_DELETE = "Delete all %1 backups of this game? They go to the Recycle Bin.",
    CONFIRM_DELETE_ONLY = "Delete the only backup of this game? It goes to the Recycle Bin.",

    DELETE_NOW = "Delete now",
    DELETED_MARK = "(deleted)",
    DELETED_LINE = "Game deleted. Its backups stay.",
    GONE_MARK = "(gone)",
    GONE_LINE = "This save is gone. Its backups stay.",
    DELETED_IN = "Game deleted. Its backups will be deleted in %1.",
    DELETED_SOON = "Game deleted. Its backups will be deleted soon.",
    -- These stand in DELETED_IN, where some languages need another case than after a number alone.
    LEFT_DAYS_ONE = "%1 day",
    LEFT_DAYS = "%1 days",
    LEFT_HOURS_ONE = "%1 hour",
    LEFT_HOURS = "%1 hours",
    LEFT_BOTH = "%1 %2",

    ACTIVE = "Active",
    LOOKING_FOR_HELPER = "Looking for the Better Saves helper...",
    SETUP_LEFT = "One step left. Press Finish setup, then download the helper.",
    SETUP_LEFT_WITHOUT_PAGE = "One step left. Get the helper.",
    OFF_TITLE = "Better Saves is off",
    -- Package.wxs puts the entry into the Start menu, with this one English name for everyone.
    HOW_TO_START = "Open Better Saves - Start in the Windows Start menu.",
    PRESS_INSTALL_AGAIN = "Press Install again.",
    GET_HELPER_AGAIN = "Get the helper again.",
    NEEDS_UPDATE = "Better Saves needs an update.",
    WINDOWS_ONLY = "Better Saves needs Windows.",
    UPDATE_FETCHING = "Updating to v%1...",
    UPDATE_WAITING = "Update v%1 goes in when you leave this save.",
    UPDATE_UNREACHABLE = "Update v%1 failed: GitHub could not be reached. The next start tries again.",
    UPDATE_WRONG_FILE = "Update v%1 failed: the file was not the right one. The next start tries again.",
    UPDATE_NOT_INSTALLED = "Update v%1 failed: Windows did not install it. The next start tries again.",
    NEW_HELPER_LINE = "Helper v%1 is available.",
    NEW_HELPER_TITLE = "Better Saves helper v%1 is available",

    TAG_GAME_SAVED = "the game saved",
    TAG_QUITTING = "on quitting",
    TAG_ASKED = "you asked",
    TAG_BEFORE_GOING_BACK = "before going back",
    TAG_COMPLETE = "complete",
    TAG_LIVE = "live save",
    TAG_NO_FULL_SAVE = "no full save",

    NOT_SET_UP = "Better Saves is not set up",
    GAME_WITHOUT_BACKUPS = "This game gets no backups.",
    OPEN_WINDOW = "Open Better Saves in the pause menu.",
    GAMES_WITHOUT_BACKUPS = "Your games get no backups.",
    PRESS_BUTTON_BELOW = "Press the button below.",
    HIDE = "Hide",
    ON_TITLE = "Better Saves is on",
    ON_LINE = "It backs up your games while you play.",

    BROUGHT_BACK = "Better Saves brought %1 back.",
    KEEPS_ONE = "Better Saves keeps %1 backup of your saves.",
    KEEPS = "Better Saves keeps %1 backups of your saves.",
    ASK_FOR_LIKE = "A like on Steam helps other players find it.",
    RATE = "Like on Steam",
    RATE_HOVER = "Opens the mod's page on Steam.",
    LATER = "Later",
    LATER_HOVER = "Asks again after a go-back, in two weeks or later.",
    NEVER = "No, thanks",
    NEVER_HOVER = "Never asks again.",
    THANKS = "Thank you!",
    OPEN_IN_STEAM = "The mod's page is open in Steam.",
    OPEN_IN_BROWSER = "The mod's page is open in your browser.",

    -- The helper writes these itself, so each is word for word as in WatcherService.cs.
    HELPER_NOT_RUNNING = "Better Saves was not running when you asked. Try again.",
    HELPER_RESTARTED = "Better Saves was restarted before it had finished. Nothing was changed. Try again.",
    HELPER_UNKNOWN_SAVE = "Better Saves does not know this save yet. Try again in a moment.",
    HELPER_SAVE_GONE = "This save is gone, so no backup was made.",
    HELPER_BACKUP_GONE = "That backup no longer exists.",
    HELPER_BACKUP_DAMAGED = "That backup is damaged and was not restored. Pick another one.",
    HELPER_SAVE_NOT_RELEASED = "The game did not close the save in time. Nothing was changed.",
    HELPER_COMMAND_WITHDRAWN = "The game stopped waiting for Better Saves. Nothing was changed.",
    HELPER_FOLDER_NOT_SHOWN = "Better Saves could not open File Explorer.",
    HELPER_SAVE_STILL_THERE = "This save is still there. Its backups were not deleted.",
    HELPER_BACKUPS_GONE = "These backups no longer exist.",
    HELPER_BACKUPS_PARTLY_DELETED = "Some of the backups could not be deleted. Try again.",
    HELPER_BACKUPS_NOT_RECYCLED = "Windows cannot move these backups to the Recycle Bin. Use Open folder and delete them there.",
    HELPER_START_NOT_CHANGED = "Better Saves could not change its start with Windows. Install the helper again.",
    HELPER_BACKUP_FAILED_NOTICE = "Better Saves: BACKUP FAILED. See the watcher log.",
    HELPER_NOT_DELETED = "Not deleted: %1",
    HELPER_NOT_UNPACKED = "The backup could not be unpacked: %1",
    HELPER_NOT_RESTORED = "Not restored: %1",
    HELPER_BACKUP_FAILED = "The backup failed: %1",
}
local HELPER_KEY_START = "HELPER_"

-- Each of these has a text for one, and in some languages another for a few.
local COUNTED_NAMES = { "DAYS", "HOURS", "KILLS", "BACKUPS", "SPAN_DAYS", "AGE_DAYS", "LEFT_DAYS", "LEFT_HOURS", "KEEPS" }
local FORM = { ONE = "_ONE", FEW = "_FEW", MANY = "" }

local function endsLikeTwoToFour(number)
    local lastDigit = number % 10
    local lastTwoDigits = number % 100
    return lastDigit >= 2 and lastDigit <= 4 and (lastTwoDigits < 12 or lastTwoDigits > 14)
end

local PLURAL_FORM_MAP = {
    SAME = function()
        return FORM.MANY
    end,
    ENGLISH = function(number)
        return number == 1 and FORM.ONE or FORM.MANY
    end,
    FRENCH = function(number)
        return number < 2 and FORM.ONE or FORM.MANY
    end,
    RUSSIAN = function(number)
        if number % 10 == 1 and number % 100 ~= 11 then
            return FORM.ONE
        end
        return endsLikeTwoToFour(number) and FORM.FEW or FORM.MANY
    end,
    POLISH = function(number)
        if number == 1 then
            return FORM.ONE
        end
        return endsLikeTwoToFour(number) and FORM.FEW or FORM.MANY
    end,
    CZECH = function(number)
        if number == 1 then
            return FORM.ONE
        end
        return number >= 2 and number <= 4 and FORM.FEW or FORM.MANY
    end,
    ROMANIAN = function(number)
        if number == 1 then
            return FORM.ONE
        end
        local lastTwoDigits = number % 100
        return (number == 0 or (lastTwoDigits >= 1 and lastTwoDigits <= 19)) and FORM.FEW or FORM.MANY
    end,
}

-- The game reads the translations of mods since 42.15, and an older one leaves the texts in English.
local function readTranslation(key)
    local succeeded, text = pcall(function()
        return getTextOrNull(KEY_START .. key, "%1", "%2", "%3", "%4")
    end)
    return succeeded and text or nil
end

local TEXT = {}

for key, english in pairs(ENGLISH) do
    TEXT[key] = readTranslation(key) or english
end
for _, name in ipairs(COUNTED_NAMES) do
    TEXT[name .. FORM.FEW] = readTranslation(name .. FORM.FEW)
end

-- The game draws nothing for a letter that its font lacks, and its Chinese one lacks many simplified letters.
-- LETTER_PAIRS names each of them, followed by the traditional letter to show in its place.
local function replaceMissingLetters()
    local letterPairs = readTranslation("LETTER_PAIRS")
    if not letterPairs then
        return
    end
    local replacementMap = {}
    for index = 1, #letterPairs - 1, 2 do
        local letter = string.sub(letterPairs, index, index)
        if getTextManager():MeasureStringX(UIFont.Small, letter) == 0 then
            replacementMap[letter] = string.sub(letterPairs, index + 1, index + 1)
        end
    end
    for key in pairs(ENGLISH) do
        TEXT[key] = string.gsub(TEXT[key], ".", replacementMap)
    end
end

pcall(replaceMissingLetters)

-- The game reads the entry in its list of mods before it knows its language, and would leave it in English.
pcall(function()
    Translator.readModTranslation(getModInfoByID(MOD_ID))
end)

-- Whole numbers go out without a decimal point or an exponent, whatever the game's number formatting does.
local function toWholeNumberText(value)
    return tostring(math.floor(value + 0.5))
end

-- A number is filled in as a whole one.
local function fill(text, first, second, third, fourth)
    local values = { first, second, third, fourth }
    local filledText = string.gsub(text, "%%(%d)", function(place)
        local value = values[tonumber(place)]
        return type(value) == "number" and toWholeNumberText(value) or value
    end)
    return filledText
end

local findForm = PLURAL_FORM_MAP[TEXT.PLURAL_RULE] or PLURAL_FORM_MAP.ENGLISH

-- Takes one of COUNTED_NAMES and a whole number from 0.
local function count(name, number)
    return fill(TEXT[name .. findForm(number)] or TEXT[name], number)
end

-- Takes the texts too, since a report is in English for everyone.
local function describeSeconds(seconds, texts)
    local minutes = math.floor(seconds / 60)
    local remainingSeconds = seconds - minutes * 60
    if minutes == 0 then
        return fill(texts.SPAN_SECONDS, remainingSeconds)
    end
    local minutesText = fill(texts.SPAN_MINUTES, minutes)
    if remainingSeconds == 0 then
        return minutesText
    end
    return fill(texts.SPAN_BOTH, minutesText, fill(texts.SPAN_SECONDS, remainingSeconds))
end

local helperLineMap = {}
local helperLineStartMap = {}

for key, english in pairs(ENGLISH) do
    if string.sub(key, 1, #HELPER_KEY_START) == HELPER_KEY_START then
        -- Behind these the helper puts what Windows said.
        local lineStart = string.match(english, "^(.+)%%1$")
        if lineStart then
            helperLineStartMap[lineStart] = TEXT[key]
        else
            helperLineMap[english] = TEXT[key]
        end
    end
end

-- A line that a newer helper says in other words comes back as it is.
local function translateHelperLine(line)
    if helperLineMap[line] then
        return helperLineMap[line]
    end
    for lineStart, text in pairs(helperLineStartMap) do
        if string.sub(line, 1, #lineStart) == lineStart then
            return fill(text, string.sub(line, #lineStart + 1))
        end
    end
    return line
end

BetterSavesText.ENGLISH = ENGLISH
BetterSavesText.TEXT = TEXT
BetterSavesText.toWholeNumberText = toWholeNumberText
BetterSavesText.fill = fill
BetterSavesText.count = count
BetterSavesText.describeSeconds = describeSeconds
BetterSavesText.translateHelperLine = translateHelperLine
