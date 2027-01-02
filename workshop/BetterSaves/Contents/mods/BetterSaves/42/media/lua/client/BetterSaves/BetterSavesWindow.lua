-- A game update that changes one of the game's screens must cost a button here, never the backups or that screen.

require "BetterSaves/BetterSavesClient"
require "BetterSaves/BetterSavesReport"
require "BetterSaves/BetterSavesUpdate"

if not (BetterSaves and BetterSavesUpdate and ISPanel and ISButton and ISScrollingListBox and ISModalRichText and ISComboBox) then
    return
end

local MOD_ID = "BetterSaves"
local MOD_NAME = "Better Saves"
-- The game opens only a few sites, and refuses any other such as github.com without a word.
local WORKSHOP_PAGE_START = "https://steamcommunity.com/sharedfiles/filedetails/?id="
local DISCUSSIONS_PAGE_START = "https://steamcommunity.com/sharedfiles/filedetails/discussions/"
local PUBLIC_WORKSHOP_ID = "3865082558"
local REPORT_THREAD_PAGE = "https://steamcommunity.com/workshop/filedetails/discussion/" .. PUBLIC_WORKSHOP_ID .. "/581691869211214090/"
local PROJECT_ADDRESS = "github.com/nikosdaridis/better-saves-project-zomboid"
local RELEASES_PAGE = "https://" .. PROJECT_ADDRESS .. "/releases"
local INSTALLER_LINK = RELEASES_PAGE .. "/download/v%s/BetterSavesSetup.msi"
local MULTIPLAYER_GAME_MODE = "Multiplayer"
local MODAL_YES = "YES"
local COMPLETENESS_HOT = "hot"
local TROUBLE = BetterSaves.TROUBLE

local FONT_HEIGHT_SMALL = getTextManager():getFontHeight(UIFont.Small)
local FONT_HEIGHT_MEDIUM = getTextManager():getFontHeight(UIFont.Medium)
local BUTTON_HEIGHT = FONT_HEIGHT_SMALL + 6
local BORDER_SPACING = 10
local ROW_PADDING = 4

local QUIET_BUTTON_OPACITY = 0.7

local LIST_MINIMUM_ROW_COUNT = 5
local ROWS_BELOW_PICKED_ONE = 2
local SCROLL_BAR_ROOM = BORDER_SPACING * 2

local CONFIRMATION_WIDTH_IN_LINES = 22
local CONFIRMATION_HEIGHT_IN_LINES = 8

-- These are the game's own numbers, from its MainScreen.lua.
local LOGO = { MARGIN = 50, REFERENCE_SCREEN_WIDTH = 1920 }
local MENU_GROUP_SPACING = 16

-- OWN_SIZE is how large the game writes the picture of a save, and OWN_FONT_HEIGHT is its small font at 1x.
local PICTURE = { OWN_SIZE = 256, OWN_FONT_HEIGHT = 19, MAXIMUM_SCALE = 2, MINIMUM_SIZE = 64, OLDER_FROM_MS = 30000, STRIP_OPACITY = 0.7 }

local SIZE = { BYTES_PER_MEGABYTE = 1048576, MEGABYTES_PER_GIGABYTE = 1024, GIGABYTES_FROM_MEGABYTES = 1000, WHOLE_FROM = 10 }

local PROGRESS = { WIDTH_IN_LINES = 10, INSET = 1, FULL_PERCENT = 100 }

local TIME = {
    MILLISECONDS_PER_SECOND = 1000,
    MILLISECONDS_PER_MINUTE = 60000,
    MILLISECONDS_PER_HOUR = 3600000,
    MILLISECONDS_PER_DAY = 86400000,
    HOURS_PER_DAY = 24,
}

local MONTH_COUNT = 12

-- Each of these makes the widest text of its kind, so no row is ever cut.
local WIDEST = {
    TIME_TEXT = "2026-12-28 23:59",
    GAME_DATE_FORMAT = "1993-%s-28 23:59",
    AGES_MS = { 0, 59 * TIME.MILLISECONDS_PER_MINUTE, 23 * TIME.MILLISECONDS_PER_HOUR, 999 * TIME.MILLISECONDS_PER_DAY },
    HOURS_SURVIVED = 999 * TIME.HOURS_PER_DAY,
    KILLS = 9999,
    BACKUP_COUNT = 250,
    TOTAL_BYTES = 999 * SIZE.BYTES_PER_MEGABYTE,
}

local COLOR = {
    TEXT = { r = 0.9, g = 0.9, b = 0.9 },
    MUTED = { r = 0.6, g = 0.6, b = 0.6 },
    GOOD = { r = 0.55, g = 0.95, b = 0.55 },
    WARNING = { r = 1.0, g = 0.6, b = 0.3 },
    DEAD = { r = 0.95, g = 0.45, b = 0.45 },
    BAR_BACKGROUND = { r = 0.15, g = 0.15, b = 0.15 },
}

local TROUBLE_COLOR = { [TROUBLE.DEAD] = COLOR.DEAD, [TROUBLE.BITTEN] = COLOR.WARNING, [TROUBLE.INFECTED] = COLOR.WARNING }

local TEXT = BetterSavesText.TEXT
local fill = BetterSavesText.fill
local count = BetterSavesText.count

local LINK_NOT_COPIED_TEXT = fill(TEXT.LINK_NOT_COPIED, PROJECT_ADDRESS)
local CUT_OFF_MARK = "..."
local IN_BRACKETS = "  (%s)"

local TROUBLE_NAME_MAP = { [TROUBLE.DEAD] = TEXT.DEAD, [TROUBLE.BITTEN] = TEXT.BITTEN, [TROUBLE.INFECTED] = TEXT.INFECTED }
local TROUBLE_LINE_MAP = { [TROUBLE.DEAD] = TEXT.CONFIRM_DEAD, [TROUBLE.BITTEN] = TEXT.CONFIRM_BITTEN, [TROUBLE.INFECTED] = TEXT.CONFIRM_INFECTED }

-- The keys are the words that BetterSavesClient.lua puts behind a character's name.
local CONDITION_NAME_MAP = {
    healthy = TEXT.HEALTHY,
    ["a little hurt"] = TEXT.LITTLE_HURT,
    injured = TEXT.INJURED,
    ["severe injuries"] = TEXT.SEVERE_INJURIES,
    ["critical injuries"] = TEXT.CRITICAL_INJURIES,
}

local function describeOff(wayBack)
    return fill(TEXT.TITLE_AND_LINE, TEXT.OFF_TITLE, wayBack)
end

local function describeHealth(hasWorkshopPage)
    -- The keys are the words of BetterSaves.HEALTH.
    return {
        protected = TEXT.ACTIVE,
        checking = TEXT.LOOKING_FOR_HELPER,
        missing = hasWorkshopPage and TEXT.SETUP_LEFT or TEXT.SETUP_LEFT_WITHOUT_PAGE,
        stopped = describeOff(hasWorkshopPage and TEXT.PRESS_INSTALL_AGAIN or TEXT.GET_HELPER_AGAIN),
        outdated = TEXT.NEEDS_UPDATE,
    }
end

local UPDATE = { WAITING = "waiting", INSTALLING = "installing", BY_HAND = "byHand" }

-- The keys are the words for an update in ModProtocol.cs.
local UPDATE_LINE = {
    fetching = TEXT.UPDATE_FETCHING,
    waiting = TEXT.UPDATE_WAITING,
    installing = TEXT.UPDATE_FETCHING,
    unreachable = TEXT.UPDATE_UNREACHABLE,
    ["wrong-file"] = TEXT.UPDATE_WRONG_FILE,
    ["not-installed"] = TEXT.UPDATE_NOT_INSTALLED,
}

-- After a wrong file the link would bring the same file again.
local HAS_LINK = { [UPDATE.BY_HAND] = true, unreachable = true, ["not-installed"] = true }

-- The keys are the words for a save that is gone in ModProtocol.cs, and each line is for backups that stay.
local ABSENCE = {
    deleted = { mark = "  " .. TEXT.DELETED_MARK, line = TEXT.DELETED_LINE },
    gone = { mark = "  " .. TEXT.GONE_MARK, line = TEXT.GONE_LINE },
}

-- The keys are words of BackupNaming.cs.
local ROW_TAG = {
    gamesave = TEXT.TAG_GAME_SAVED,
    sessionend = TEXT.TAG_QUITTING,
    manual = TEXT.TAG_ASKED,
    prerestore = TEXT.TAG_BEFORE_GOING_BACK,
    full = TEXT.TAG_COMPLETE,
    closed = TEXT.TAG_COMPLETE,
    live = TEXT.TAG_LIVE,
    hot = TEXT.TAG_NO_FULL_SAVE,
}

local runGuarded = BetterSaves.runGuarded
local tryGet = BetterSaves.tryGet
local HEALTH = BetterSaves.HEALTH

-- Returns the lines that take the place of a health's own line while a newer helper is out.
local function describeUpdates(healthLineMap, version)
    local lineMap = { [HEALTH.PROTECTED] = {}, [HEALTH.OUTDATED] = {} }
    if not version then
        return lineMap
    end
    for updateState, line in pairs(UPDATE_LINE) do
        local updateLine = fill(line, version)
        lineMap[HEALTH.PROTECTED][updateState] = fill(TEXT.TITLE_AND_LINE, healthLineMap.protected, updateLine)
        lineMap[HEALTH.OUTDATED][updateState] = updateLine
    end
    lineMap[HEALTH.PROTECTED][UPDATE.BY_HAND] = fill(TEXT.TITLE_AND_LINE, healthLineMap.protected, fill(TEXT.NEW_HELPER_LINE, version))
    return lineMap
end

local function measureText(text, font)
    return getTextManager():MeasureStringX(font or UIFont.Small, text)
end

local function measureWidest(texts, font)
    local widest = 0
    for _, text in pairs(texts) do
        widest = math.max(widest, measureText(text, font))
    end
    return widest
end

local function fitText(text, width, font)
    if measureText(text, font) <= width then
        return text
    end
    local roomWidth = width - measureText(CUT_OFF_MARK, font)
    local fittingLength = 0
    local tooLongLength = #text
    while tooLongLength - fittingLength > 1 do
        local length = math.floor((fittingLength + tooLongLength) / 2)
        if measureText(string.sub(text, 1, length), font) <= roomWidth then
            fittingLength = length
        else
            tooLongLength = length
        end
    end
    return string.sub(text, 1, fittingLength) .. CUT_OFF_MARK
end

local function isHealthy(health)
    return health == HEALTH.PROTECTED
end

local function needsSetup(health)
    return health == HEALTH.MISSING or health == HEALTH.STOPPED
end

local function isWindows()
    if type(isSystemWindows) ~= "function" then
        return true
    end
    local succeeded, answer = pcall(isSystemWindows)
    return not succeeded or answer == true
end

local function toSaveName(saveKey)
    local separatorIndex = string.find(saveKey, "/", 1, true)
    return separatorIndex and string.sub(saveKey, separatorIndex + 1) or saveKey
end

local function findWorkshopPage()
    local workshopId = nil
    runGuarded("looking for the mod's Workshop page", function()
        workshopId = getModInfoByID(MOD_ID):getWorkshopID()
    end)
    return workshopId and workshopId ~= "" and WORKSHOP_PAGE_START .. workshopId or nil
end

-- Returns whether the page opened in Steam, over the game, and not in the browser.
local function openPage(page)
    if isSteamOverlayEnabled() then
        activateSteamOverlayToWebPage(page)
        return true
    end
    openUrl(page)
    return false
end

-- Only the public item has the thread, so a copy of the mod under another item opens its own list of threads.
local function findReportPage(workshopPage)
    local workshopId = string.match(workshopPage, "%d+$")
    return workshopId == PUBLIC_WORKSHOP_ID and REPORT_THREAD_PAGE or DISCUSSIONS_PAGE_START .. workshopId
end

local function findSavesWithoutMod()
    local folders = {}
    for _, folder in ipairs(getFullSaveDirectoryTable()) do
        local saveInfo = getSaveInfo(folder)
        local isLocalSave = saveInfo and saveInfo.gameMode ~= nil and saveInfo.gameMode ~= MULTIPLAYER_GAME_MODE
        if isLocalSave and saveInfo.activeMods and not saveInfo.activeMods:isModActive(MOD_ID) then
            folders[#folders + 1] = folder
        end
    end
    return folders
end

local function switchModOnForSave(folder)
    local saveInfo = getSaveInfo(folder)
    local defaultMods = ActiveMods.getById("default")
    local currentMods = ActiveMods.getById("currentGame")

    currentMods:copyFrom(saveInfo.activeMods or defaultMods)
    currentMods:setModActive(MOD_ID, true)
    manipulateSavefile(folder, "WriteModsDotTxt")

    -- The game expects this list to be the default one while no save is being set up.
    currentMods:copyFrom(defaultMods)
end

BetterSavesWindow = ISPanel:derive("BetterSavesWindow")
BetterSavesWindow.instance = nil

local loadedPictureMap = {}
local missingPictureMap = {}

local function findPicture(backup)
    local pictureName = backup.picture
    if pictureName == "" or missingPictureMap[pictureName] then
        return nil
    end
    local picture = loadedPictureMap[pictureName]
    if picture then
        return picture
    end

    -- The game never retries a picture it once failed to load, so it is asked only for a file that is there.
    local picturePath = BetterSaves.getPicturePath(pictureName)
    local succeeded, texture = pcall(function()
        return fileExists(picturePath) and getTexture(picturePath) or nil
    end)
    if succeeded and texture then
        loadedPictureMap[pictureName] = texture
        return texture
    end
    missingPictureMap[pictureName] = true
    return nil
end

local function toGameDate(gameDateText)
    local year, month, day, clock = string.match(gameDateText, "^(%d+)%-(%d+)%-(%d+) (%d+:%d+)$")
    local monthName = month and TEXT["MONTH_" .. tostring(tonumber(month))]
    if not monthName then
        return gameDateText
    end
    return fill(TEXT.GAME_DATE, tostring(tonumber(day)), monthName, year, clock)
end

-- A backup without a full save says so first, whatever it was made for.
local function findRowTag(backup)
    if backup.completeness == COMPLETENESS_HOT then
        return ROW_TAG.hot
    end
    return ROW_TAG[backup.why] or ROW_TAG[backup.completeness] or backup.completeness
end

local function describeSpan(milliseconds)
    if milliseconds < TIME.MILLISECONDS_PER_MINUTE then
        return fill(TEXT.SPAN_SECONDS, math.floor(milliseconds / TIME.MILLISECONDS_PER_SECOND))
    elseif milliseconds < TIME.MILLISECONDS_PER_HOUR then
        return fill(TEXT.SPAN_MINUTES, math.floor(milliseconds / TIME.MILLISECONDS_PER_MINUTE))
    elseif milliseconds < TIME.MILLISECONDS_PER_DAY then
        return fill(TEXT.SPAN_HOURS, math.floor(milliseconds / TIME.MILLISECONDS_PER_HOUR))
    end
    return count("SPAN_DAYS", math.floor(milliseconds / TIME.MILLISECONDS_PER_DAY))
end

local function describePictureOlder(backup)
    local olderMs = backup.unixMs - backup.pictureUnixMs
    if backup.picture == "" or backup.pictureUnixMs <= 0 or olderMs < PICTURE.OLDER_FROM_MS then
        return nil
    end
    return fill(TEXT.PICTURE_OLDER, describeSpan(olderMs))
end

local function isAbsent(save)
    return save ~= nil and save.absence ~= nil and ABSENCE[save.absence] ~= nil
end

-- Rounded up to a whole hour, so it never says that no time is left.
local function describeTimeLeft(milliseconds)
    local hours = math.ceil(milliseconds / TIME.MILLISECONDS_PER_HOUR)
    local days = math.floor(hours / TIME.HOURS_PER_DAY)
    hours = hours - days * TIME.HOURS_PER_DAY

    if days == 0 then
        return count("LEFT_HOURS", hours)
    end
    local daysText = count("LEFT_DAYS", days)
    return hours > 0 and fill(TEXT.LEFT_BOTH, daysText, count("LEFT_HOURS", hours)) or daysText
end

local function describeAbsence(save)
    if save.backupsDeletedUnixMs <= 0 then
        return ABSENCE[save.absence].line, COLOR.TEXT
    end
    local leftMs = save.backupsDeletedUnixMs - getTimestampMs()
    return leftMs > 0 and fill(TEXT.DELETED_IN, describeTimeLeft(leftMs)) or TEXT.DELETED_SOON, COLOR.WARNING
end

local function describeFacts(facts, isDead)
    local days = math.floor(facts.hoursSurvived / TIME.HOURS_PER_DAY)
    local survivedText = days > 0 and count("DAYS", days) or count("HOURS", facts.hoursSurvived)
    local text = fill(TEXT.LIST, survivedText, count("KILLS", facts.kills))
    if isDead then
        return text
    end
    return fill(TEXT.LIST, text, CONDITION_NAME_MAP[facts.condition] or facts.condition)
end

local function describeSize(bytes)
    local size, sizeText = bytes / SIZE.BYTES_PER_MEGABYTE, TEXT.SIZE_MB
    if size >= SIZE.GIGABYTES_FROM_MEGABYTES then
        size, sizeText = size / SIZE.MEGABYTES_PER_GIGABYTE, TEXT.SIZE_GB
    end
    if size >= SIZE.WHOLE_FROM then
        return fill(sizeText, size)
    end
    local numberText = string.gsub(string.format("%.1f", size), "%.", TEXT.DECIMAL_SIGN)
    return fill(sizeText, numberText)
end

local function describeTotal(backupCount, totalBytes)
    return fill(TEXT.LIST, count("BACKUPS", backupCount), describeSize(totalBytes))
end

local function buildRow(backup, characterLineWidth, pictureLineWidth)
    local trouble = BetterSaves.findTrouble(backup)
    local gameDate = backup.gameDateText ~= "" and toGameDate(backup.gameDateText) or nil
    local characterLine = nil
    if backup.characterName ~= "" then
        characterLine = trouble and fill(TEXT.LIST, backup.characterName, TROUBLE_NAME_MAP[trouble]) or backup.characterName
        characterLine = fitText(characterLine, characterLineWidth)
    end
    local factsLine = backup.facts and fitText(describeFacts(backup.facts, trouble == TROUBLE.DEAD), characterLineWidth) or nil
    local pictureOlderLine = describePictureOlder(backup)
    if pictureOlderLine then
        pictureOlderLine = fitText(pictureOlderLine, pictureLineWidth)
    end

    return {
        backup = backup,
        file = backup.file,
        color = trouble and TROUBLE_COLOR[trouble] or COLOR.TEXT,
        gameDateLine = (gameDate or TEXT.NO_GAME_DATE) .. (trouble and string.format(IN_BRACKETS, TROUBLE_NAME_MAP[trouble]) or ""),
        characterLine = characterLine,
        factsLine = factsLine,
        pictureOlderLine = pictureOlderLine,
        pictureOlderWidth = pictureOlderLine and measureText(pictureOlderLine) or 0,
        tag = findRowTag(backup),
        age = "",
    }
end

local function refreshAge(row)
    row.age = BetterSaves.describeAge(row.backup.unixMs)
end

local function findLogoRight(screenWidth)
    local succeeded, logoRight = pcall(function()
        local mainScreen = MainScreen.instance
        local logo = mainScreen.logoTexture
        local scale = math.min(mainScreen:calcLogoHeight() / logo:getHeight(), screenWidth / LOGO.REFERENCE_SCREEN_WIDTH)
        return LOGO.MARGIN * (screenWidth / LOGO.REFERENCE_SCREEN_WIDTH) + logo:getWidth() * scale
    end)
    return succeeded and type(logoRight) == "number" and logoRight or nil
end

local function measureRowWidth()
    local nowMs = getTimestampMs()
    local ages = {}
    for index, ageMs in ipairs(WIDEST.AGES_MS) do
        ages[index] = BetterSaves.describeAge(nowMs - ageMs)
    end
    local gameDates = { TEXT.NO_GAME_DATE }
    for month = 1, MONTH_COUNT do
        gameDates[#gameDates + 1] = toGameDate(string.format(WIDEST.GAME_DATE_FORMAT, tostring(month)))
    end

    local troubleWidth = measureWidest(TROUBLE_NAME_MAP, UIFont.Medium) + measureText(string.format(IN_BRACKETS, ""), UIFont.Medium)
    local firstLineWidth = measureText(WIDEST.TIME_TEXT) + BORDER_SPACING + measureWidest(ages)
    local secondLineWidth = measureWidest(gameDates, UIFont.Medium) + troubleWidth + BORDER_SPACING + measureWidest(ROW_TAG)
    return ROW_PADDING * 2 + math.max(firstLineWidth, secondLineWidth) + SCROLL_BAR_ROOM
end

local function measureFactsWidth()
    local factsLines = {}
    for condition in pairs(CONDITION_NAME_MAP) do
        factsLines[#factsLines + 1] = describeFacts({ hoursSurvived = WIDEST.HOURS_SURVIVED, kills = WIDEST.KILLS, condition = condition }, false)
    end
    return measureWidest(factsLines)
end

local function findWidestText(texts)
    local widestText, widestWidth = "", 0
    for _, text in ipairs(texts) do
        local width = measureText(text)
        if width > widestWidth then
            widestText, widestWidth = text, width
        end
    end
    return widestText
end

local function measureStatusWidth(healthLineMap, updateLineMap, hasWorkshopPage)
    local setupTitle = hasWorkshopPage and findWidestText({ TEXT.FINISH_SETUP, TEXT.INSTALL_AGAIN }) or TEXT.COPY_LINK
    local linesWithSetup = {
        healthLineMap.missing, healthLineMap.stopped, describeOff(TEXT.HOW_TO_START),
        hasWorkshopPage and TEXT.REPORT_COPIED or TEXT.REPORT_COPIED_FOR_GITHUB,
    }
    local linesWithLink = { healthLineMap.outdated, TEXT.LINK_COPIED, LINK_NOT_COPIED_TEXT }
    local linesWithoutButton = { healthLineMap.protected, healthLineMap.checking, TEXT.WINDOWS_ONLY }
    for _, lineMap in pairs(updateLineMap) do
        for updateState, updateLine in pairs(lineMap) do
            local lines = HAS_LINK[updateState] and linesWithLink or linesWithoutButton
            lines[#lines + 1] = updateLine
        end
    end
    return math.max(
        measureWidest(linesWithSetup) + measureText(setupTitle) + BORDER_SPACING * 3,
        measureWidest(linesWithLink) + measureText(TEXT.COPY_LINK) + BORDER_SPACING * 3,
        measureWidest(linesWithoutButton)
    )
end

local function measureButtonRow(titles)
    local width = -BORDER_SPACING
    for _, title in ipairs(titles) do
        width = width + measureText(title) + BORDER_SPACING * 3
    end
    return width
end

local function planLayout(isInSave, savesLine, statusWidth, buttonsWidth, screenWidth, screenHeight)
    local layout = {}
    local maximumWidth = screenWidth - BORDER_SPACING * 2
    local maximumHeight = screenHeight - BORDER_SPACING * 2

    layout.statusY = BORDER_SPACING + FONT_HEIGHT_MEDIUM + ROW_PADDING
    local nextY = layout.statusY + BUTTON_HEIGHT + BORDER_SPACING
    layout.savesLineY = nextY
    local hasSavesLine = not isInSave and savesLine ~= nil
    if hasSavesLine then
        nextY = nextY + BUTTON_HEIGHT + BORDER_SPACING
    end
    layout.pickerY = nextY
    if not isInSave then
        nextY = nextY + BUTTON_HEIGHT + BORDER_SPACING
    end
    layout.bodyY = nextY
    -- The line about a save that is gone comes and goes, so the screen must have room for it from the start.
    layout.absenceHeight = isInSave and 0 or BUTTON_HEIGHT + BORDER_SPACING
    local heightAroundBody = layout.bodyY + BORDER_SPACING + BUTTON_HEIGHT + BORDER_SPACING
    local bodyRoom = maximumHeight - heightAroundBody - layout.absenceHeight

    local rowWidth = measureRowWidth()
    local detailsRoom = maximumWidth - BORDER_SPACING * 3 - rowWidth
    local underPictureHeight = FONT_HEIGHT_SMALL * 2 + ROW_PADDING * 2 + BUTTON_HEIGHT
    local pictureSide = math.min(PICTURE.OWN_SIZE * FONT_HEIGHT_SMALL / PICTURE.OWN_FONT_HEIGHT, PICTURE.OWN_SIZE * PICTURE.MAXIMUM_SCALE)
    pictureSide = math.floor(math.min(pictureSide, bodyRoom - ROW_PADDING - underPictureHeight, detailsRoom))
    if pictureSide < PICTURE.MINIMUM_SIZE then
        pictureSide = 0
    end
    layout.pictureSide = pictureSide

    local factsWidth = math.min(measureFactsWidth(), detailsRoom)
    local detailsWidth = math.max(pictureSide, factsWidth, measureText(TEXT.RESTORE) + BORDER_SPACING * 2, measureText(TEXT.PICK_A_BACKUP))
    local savesWidth = hasSavesLine and (measureText(savesLine) + BORDER_SPACING * 3 + measureText(TEXT.SWITCH_ON)) or 0
    local contentWidth = math.max(rowWidth + BORDER_SPACING + detailsWidth, statusWidth, savesWidth, buttonsWidth)
    layout.width = math.min(maximumWidth, contentWidth + BORDER_SPACING * 2)
    layout.listWidth = layout.width - BORDER_SPACING * 3 - detailsWidth
    layout.detailsX = BORDER_SPACING + layout.listWidth + BORDER_SPACING
    layout.detailsWidth = detailsWidth

    layout.rowHeight = FONT_HEIGHT_SMALL + FONT_HEIGHT_MEDIUM + ROW_PADDING * 3
    layout.characterY = layout.bodyY + (pictureSide > 0 and pictureSide + ROW_PADDING or 0)
    layout.factsY = layout.characterY + FONT_HEIGHT_SMALL
    layout.restoreY = layout.factsY + FONT_HEIGHT_SMALL + ROW_PADDING * 2
    local detailsHeight = layout.restoreY + BUTTON_HEIGHT - layout.bodyY
    layout.bodyHeight = math.min(bodyRoom, math.max(detailsHeight, layout.rowHeight * LIST_MINIMUM_ROW_COUNT))
    layout.height = heightAroundBody + layout.bodyHeight
    layout.buttonY = layout.height - BORDER_SPACING - BUTTON_HEIGHT
    return layout
end

local function addButton(window, x, y, title, onClick)
    local button = ISButton:new(x, y, measureText(title) + BORDER_SPACING * 2, BUTTON_HEIGHT, title, window, onClick)
    button:initialise()
    button:instantiate()
    window:addChild(button)
    return button
end

-- The cards use these too.
BetterSavesWindow.BUTTON_HEIGHT = BUTTON_HEIGHT
BetterSavesWindow.BORDER_SPACING = BORDER_SPACING
BetterSavesWindow.measureText = measureText
BetterSavesWindow.measureButtonRow = measureButtonRow
BetterSavesWindow.fitText = fitText
BetterSavesWindow.addButton = addButton
BetterSavesWindow.findWorkshopPage = findWorkshopPage
BetterSavesWindow.openPage = openPage

function BetterSavesWindow:createChildren()
    local layout = self.layout

    -- It keeps the width it is made with, whichever of its two titles it shows.
    self.setupButton = addButton(self, 0, layout.statusY, findWidestText({ TEXT.FINISH_SETUP, TEXT.INSTALL_AGAIN }), BetterSavesWindow.onFinishSetup)
    self.setupButton:setX(self.width - BORDER_SPACING - self.setupButton.width)
    self.linkButton = addButton(self, 0, layout.statusY, TEXT.COPY_LINK, BetterSavesWindow.onCopyLink)
    self.linkButton:setX(self.width - BORDER_SPACING - self.linkButton.width)
    self.switchOnButton = addButton(self, 0, layout.savesLineY, TEXT.SWITCH_ON, BetterSavesWindow.onSwitchOn)
    self.switchOnButton:setX(self.width - BORDER_SPACING - self.switchOnButton.width)

    self.savePicker = ISComboBox:new(BORDER_SPACING, layout.pickerY, self.width - BORDER_SPACING * 2, BUTTON_HEIGHT, self, BetterSavesWindow.onSavePicked)
    self.savePicker:initialise()
    self.savePicker:instantiate()
    self:addChild(self.savePicker)

    self.deleteButton = addButton(self, 0, layout.bodyY, TEXT.DELETE_NOW, BetterSavesWindow.onDeletePressed)
    self.deleteButton:setX(self.width - BORDER_SPACING - self.deleteButton.width)

    self.list = ISScrollingListBox:new(BORDER_SPACING, layout.bodyY, layout.listWidth, layout.bodyHeight)
    self.list:initialise()
    self.list:instantiate()
    self.list.font = UIFont.Small
    self.list.itemheight = layout.rowHeight
    self.list.drawBorder = true
    self.list.doDrawItem = BetterSavesWindow.drawBackupRow
    self.list:setOnMouseDoubleClick(self, BetterSavesWindow.onRestorePressed)
    self:addChild(self.list)

    self.noPictureWidth = measureText(TEXT.NO_PICTURE)
    self.restoreButton = addButton(self, layout.detailsX, layout.restoreY, TEXT.RESTORE, BetterSavesWindow.onRestorePressed)
    self.restoreButton:enableAcceptColor()

    self.backUpButton = addButton(self, BORDER_SPACING, layout.buttonY, TEXT.BACK_UP_NOW, BetterSavesWindow.onBackUpNow)
    self.closeButton = addButton(self, 0, layout.buttonY, TEXT.CLOSE, BetterSavesWindow.close)
    self.folderButton = addButton(self, 0, layout.buttonY, TEXT.OPEN_FOLDER, BetterSavesWindow.onOpenFolder)
    self.workshopButton = addButton(self, 0, layout.buttonY, TEXT.WORKSHOP_PAGE, BetterSavesWindow.onWorkshopPage)
    self.workshopButton:setTooltip(TEXT.WORKSHOP_PAGE_HOVER)
    self.workshopButton:setVisible(self.workshopPage ~= nil)
    self.reportButton = addButton(self, 0, layout.buttonY, TEXT.REPORT_PROBLEM, BetterSavesWindow.onReportProblem)
    self.reportButton:setTooltip(TEXT.REPORT_PROBLEM_HOVER)
    self.buttonsFromRight = { self.closeButton, self.folderButton, self.workshopButton, self.reportButton }
end

-- Open folder is not always there, and then the buttons left of it close the gap.
function BetterSavesWindow:placeButtonsFromRight()
    local rightX = self.width - BORDER_SPACING
    for _, button in ipairs(self.buttonsFromRight) do
        if button:isVisible() then
            button:setX(rightX - button.width)
            rightX = button.x - BORDER_SPACING
        end
    end
    self.totalRightX = rightX
end

function BetterSavesWindow:fillSavePicker()
    local pickedIndex = 0
    local firstIndexOfSaveThere = nil

    -- Once the backups of a save that is gone are deleted, nothing is left of it to show.
    if isAbsent(self.save) and not BetterSaves.getSave(self.saveKey) then
        self.saveKey = nil
    end

    self.savePicker:clear()
    for _, save in ipairs(BetterSaves.getSaves()) do
        local mark = isAbsent(save) and ABSENCE[save.absence].mark or ""
        self.savePicker:addOptionWithData(save.key .. mark, save.key)
        if self.saveKey and string.lower(save.key) == string.lower(self.saveKey) then
            pickedIndex = self.savePicker:getOptionCount()
        end
        if mark == "" and not firstIndexOfSaveThere then
            firstIndexOfSaveThere = self.savePicker:getOptionCount()
        end
    end

    if self.saveKey and pickedIndex == 0 then
        -- The window is about this save even though it has no backups yet.
        self.savePicker:addOptionWithData(self.saveKey, self.saveKey)
        pickedIndex = self.savePicker:getOptionCount()
    elseif not self.saveKey and self.savePicker:getOptionCount() > 0 then
        pickedIndex = firstIndexOfSaveThere or 1
        self.saveKey = self.savePicker:getOptionData(pickedIndex)
    end
    self.savePicker.selected = pickedIndex
end

function BetterSavesWindow:fillList()
    local pickedRow = self:getPickedRow()
    local fileToPick = self.fileToPick
    local pickedFile = fileToPick or (pickedRow and pickedRow.file)
    self.fileToPick = nil

    self.save = BetterSaves.getSave(self.saveKey)
    -- A picture that could not be loaded may be there now.
    missingPictureMap = {}

    local totalBytes = 0
    self.list:clear()
    for _, backup in ipairs(BetterSaves.getBackups(self.saveKey)) do
        local row = buildRow(backup, self.layout.detailsWidth, self.layout.pictureSide - ROW_PADDING * 2)
        refreshAge(row)
        self.list:addItem(backup.file, row)
        totalBytes = totalBytes + backup.sizeBytes
        if backup.file == pickedFile then
            self.list.selected = #self.list.items
        end
    end
    local backupCount = #self.list.items
    if fileToPick then
        -- The backup from before a bite can lie far below the ones that the list shows first.
        pcall(function() self.list:ensureVisible(math.min(self.list.selected + ROWS_BELOW_PICKED_ONE, backupCount)) end)
    end
    self.totalLine = backupCount > 0 and describeTotal(backupCount, totalBytes) or nil
    self.totalWidth = self.totalLine and measureText(self.totalLine) or 0
    self.shownRevision = BetterSaves.getBackupListRevision()
    self.agesMinute = math.floor(getTimestampMs() / TIME.MILLISECONDS_PER_MINUTE)
end

function BetterSavesWindow:getPickedRow()
    local pickedItem = self.list.items[self.list.selected]
    return pickedItem and pickedItem.item or nil
end

function BetterSavesWindow:getPickedBackup()
    local pickedRow = self:getPickedRow()
    return pickedRow and pickedRow.backup or nil
end

-- Returns the line about an update or nil, and whether the player can fetch the update.
function BetterSavesWindow:findUpdateLine(health, isInSave)
    local lineMap = self.updateLineMap[health]
    if not lineMap then
        return nil, false
    end
    local updateState = BetterSaves.getHelperUpdate()
    -- Outside a save the helper needs only moments before it installs.
    if updateState == UPDATE.WAITING and not isInSave then
        updateState = UPDATE.INSTALLING
    end
    if lineMap[updateState] then
        return lineMap[updateState], HAS_LINK[updateState] == true
    end
    local isByHand = health == HEALTH.OUTDATED or BetterSaves.getReadyHelperVersion() ~= nil
    return isByHand and lineMap[UPDATE.BY_HAND] or nil, isByHand
end

function BetterSavesWindow:refreshAbsence(minute, isInSave)
    local save = not isInSave and isAbsent(self.save) and self.save or nil
    if save == self.absentSave and minute == self.absenceMinute then
        return
    end
    self.absentSave = save
    self.absenceMinute = minute
    self.absenceLine = nil
    if save then
        local line
        line, self.absenceColor = describeAbsence(save)
        self.absenceLine = fitText(line, self.deleteButton.x - BORDER_SPACING * 2)
    end
    self:placeBody(save and self.layout.absenceHeight or 0)
end

-- Moves the list and all below it down by the offset, and makes the window that much taller.
function BetterSavesWindow:placeBody(offset)
    if offset == self.bodyOffset then
        return
    end
    local layout = self.layout
    self.bodyOffset = offset
    self.list:setY(layout.bodyY + offset)
    self.restoreButton:setY(layout.restoreY + offset)
    for _, button in ipairs(self.buttonsFromRight) do
        button:setY(layout.buttonY + offset)
    end
    self:setHeight(layout.height + offset)
    self:setY(math.min(self.y, getCore():getScreenHeight() - BORDER_SPACING - self.height))
end

function BetterSavesWindow:refresh()
    local loadedSaveKey = BetterSaves.getLoadedSave()
    local health = BetterSaves.getHealth()
    local isBusy = BetterSaves.isBusy()
    local hasNewList = self.shownRevision ~= BetterSaves.getBackupListRevision()

    if loadedSaveKey then
        self.saveKey = loadedSaveKey
    elseif hasNewList then
        self:fillSavePicker()
    end
    if hasNewList then
        self:fillList()
    end

    local minute = math.floor(getTimestampMs() / TIME.MILLISECONDS_PER_MINUTE)
    if minute ~= self.agesMinute then
        self.agesMinute = minute
        for _, item in ipairs(self.list.items) do
            refreshAge(item.item)
        end
    end
    self:refreshAbsence(minute, loadedSaveKey ~= nil)

    self.health = health
    local isLinkOffered
    self.updateLine, isLinkOffered = self:findUpdateLine(health, loadedSaveKey ~= nil)
    self.savePicker:setVisible(loadedSaveKey == nil and self.savePicker:getOptionCount() > 0)
    self.setupButton:setTitle(health == HEALTH.STOPPED and TEXT.INSTALL_AGAIN or TEXT.FINISH_SETUP)
    self.setupButton:setVisible(self.workshopPage ~= nil and needsSetup(health) and isWindows())
    self.linkButton:setVisible((isLinkOffered or (self.workshopPage == nil and needsSetup(health))) and isWindows())
    if not self.linkButton:isVisible() then
        self.linkLine = nil
    end
    self.switchOnButton:setVisible(loadedSaveKey == nil and #self.savesWithoutMod > 0)
    self.deleteButton:setVisible(self.absentSave ~= nil)
    self.deleteButton:setEnable(isHealthy(health) and not isBusy)
    self.backUpButton:setVisible(loadedSaveKey ~= nil)
    self.backUpButton:setEnable(isHealthy(health) and not isBusy)
    self.restoreButton:setVisible(self:getPickedRow() ~= nil)
    self.restoreButton:setEnable(isHealthy(health) and not isBusy and self:getPickedRow() ~= nil)
    self.folderButton:setVisible(self.saveKey ~= nil and BetterSaves.canOpenBackupFolder())
    self.folderButton:setEnable(not isBusy)
    self:placeButtonsFromRight()
end

function BetterSavesWindow:prerender()
    -- First, since it can change the height that the background is drawn with.
    runGuarded("bringing the Better Saves window up to date", BetterSavesWindow.refresh, self)
    ISPanel.prerender(self)
    runGuarded("drawing the Better Saves window", BetterSavesWindow.drawTexts, self)
end

function BetterSavesWindow:drawTexts()
    self:drawHeader()
    self:drawStatus()
    self:drawAbsence()
    self:drawDetails()
    self:drawTotal()
end

function BetterSavesWindow:drawHeader()
    if self.saveKey ~= self.titleSaveKey then
        self.titleSaveKey = self.saveKey
        local title = self.saveKey and fill(TEXT.TITLE_FOR_SAVE, toSaveName(self.saveKey)) or MOD_NAME
        self.title = fitText(title, self.width - BORDER_SPACING * 2, UIFont.Medium)
    end
    self:drawText(self.title, BORDER_SPACING, BORDER_SPACING, 1, 1, 1, 1, UIFont.Medium)

    if self.savesLine and not BetterSaves.getLoadedSave() then
        self:drawText(self.savesLine, BORDER_SPACING, self.layout.savesLineY + (BUTTON_HEIGHT - FONT_HEIGHT_SMALL) / 2, COLOR.TEXT.r, COLOR.TEXT.g, COLOR.TEXT.b, 1, UIFont.Small)
    end
end

function BetterSavesWindow:drawEmptyText()
    if #self.list.items == 0 then
        local emptyText = self.saveKey and TEXT.NO_BACKUPS_OF_SAVE or TEXT.NO_BACKUPS
        self:drawText(emptyText, self.list.x + ROW_PADDING * 2, self.list.y + ROW_PADDING * 2, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
    end
end

-- The list draws its own background after prerender, so a text over it is drawn here.
function BetterSavesWindow:render()
    ISPanel.render(self)
    runGuarded("drawing the text of an empty list", BetterSavesWindow.drawEmptyText, self)
end

-- The helper can be another one than when the window was opened.
function BetterSavesWindow:findHealthLine()
    local howToStart = self.health == HEALTH.STOPPED and BetterSaves.describeStart() or nil
    return howToStart and describeOff(howToStart) or self.healthLineMap[self.health]
end

-- Only the first that holds is shown, so the order is by what matters most.
function BetterSavesWindow:findStatus()
    if self.reportLine then
        return self.reportLine.text, self.reportLine.color, nil
    end
    if self.linkLine then
        return self.linkLine.text, self.linkLine.color, nil
    end
    if not isWindows() then
        return TEXT.WINDOWS_ONLY, COLOR.WARNING, nil
    end
    if needsSetup(self.health) or self.health == HEALTH.OUTDATED then
        return self.updateLine or self:findHealthLine(), COLOR.WARNING, nil
    end
    if self.problemText then
        return self.problemText, COLOR.WARNING, nil
    end
    local activity = BetterSaves.getActivity()
    if activity then
        return self:describeActivity(activity), activity.isWarning and COLOR.WARNING or COLOR.GOOD, activity.progressPercent
    end
    if self.health == HEALTH.CHECKING then
        return self.healthLineMap.checking, COLOR.MUTED, nil
    end
    return self.updateLine or self.healthLineMap[self.health] or "", COLOR.GOOD, nil
end

function BetterSavesWindow:drawStatus()
    local text, color, progressPercent = self:findStatus()
    local textX = BORDER_SPACING
    local textY = self.layout.statusY + (BUTTON_HEIGHT - FONT_HEIGHT_SMALL) / 2
    if progressPercent then
        local barWidth = FONT_HEIGHT_SMALL * PROGRESS.WIDTH_IN_LINES
        self:drawPercentBar(textX, textY + PROGRESS.INSET, barWidth, FONT_HEIGHT_SMALL - PROGRESS.INSET * 2, progressPercent)
        textX = textX + barWidth + BORDER_SPACING
    end

    local button = (self.setupButton:isVisible() and self.setupButton) or (self.linkButton:isVisible() and self.linkButton)
    local rightX = (button and button.x or self.width) - BORDER_SPACING
    if text ~= self.statusSourceText or rightX - textX ~= self.statusRoomWidth then
        self.statusSourceText = text
        self.statusRoomWidth = rightX - textX
        self.statusText = fitText(text, self.statusRoomWidth)
    end
    self:drawText(self.statusText, textX, textY, color.r, color.g, color.b, 1, UIFont.Small)
end

function BetterSavesWindow:drawAbsence()
    if self.absenceLine then
        local color = self.absenceColor
        self:drawText(self.absenceLine, BORDER_SPACING, self.deleteButton.y + (BUTTON_HEIGHT - FONT_HEIGHT_SMALL) / 2, color.r, color.g, color.b, 1, UIFont.Small)
    end
end

function BetterSavesWindow:drawDetails()
    local layout = self.layout
    local bodyY = layout.bodyY + self.bodyOffset
    local row = self:getPickedRow()
    if not row then
        if #self.list.items > 0 then
            self:drawText(TEXT.PICK_A_BACKUP, layout.detailsX, bodyY, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
        end
        return
    end

    local side = layout.pictureSide
    if side > 0 then
        local picture = findPicture(row.backup)
        if picture then
            self:drawTextureScaledAspect(picture, layout.detailsX, bodyY, side, side, 1, 1, 1, 1)
            if row.pictureOlderLine then
                self:drawPictureOlderStrip(row, layout.detailsX, bodyY + side, side)
            end
        else
            self:drawRect(layout.detailsX, bodyY, side, side, 1, COLOR.BAR_BACKGROUND.r, COLOR.BAR_BACKGROUND.g, COLOR.BAR_BACKGROUND.b)
            local noPictureX = layout.detailsX + math.floor((side - self.noPictureWidth) / 2)
            local noPictureY = bodyY + math.floor((side - FONT_HEIGHT_SMALL) / 2)
            self:drawText(TEXT.NO_PICTURE, noPictureX, noPictureY, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
        end
        self:drawRectBorder(layout.detailsX, bodyY, side, side, 0.5, 1, 1, 1)
    end

    if row.characterLine then
        self:drawText(row.characterLine, layout.detailsX, layout.characterY + self.bodyOffset, row.color.r, row.color.g, row.color.b, 1, UIFont.Small)
    end
    if row.factsLine then
        self:drawText(row.factsLine, layout.detailsX, layout.factsY + self.bodyOffset, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
    end
end

function BetterSavesWindow:drawTotal()
    local button = self.backUpButton
    local x = button:isVisible() and button.x + button.width + BORDER_SPACING or BORDER_SPACING
    if self.totalLine and x + self.totalWidth <= self.totalRightX then
        local y = self.layout.buttonY + self.bodyOffset + (BUTTON_HEIGHT - FONT_HEIGHT_SMALL) / 2
        self:drawText(self.totalLine, x, y, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
    end
end

function BetterSavesWindow:drawPictureOlderStrip(row, x, bottomY, width)
    local stripHeight = FONT_HEIGHT_SMALL + ROW_PADDING * 2
    local stripY = bottomY - stripHeight
    self:drawRect(x, stripY, width, stripHeight, PICTURE.STRIP_OPACITY, 0, 0, 0)
    local textX = x + math.floor((width - row.pictureOlderWidth) / 2)
    self:drawText(row.pictureOlderLine, textX, stripY + ROW_PADDING, COLOR.TEXT.r, COLOR.TEXT.g, COLOR.TEXT.b, 1, UIFont.Small)
end

function BetterSavesWindow:drawPercentBar(x, y, width, height, percent)
    local filledWidth = math.floor(width * math.max(0, math.min(percent, PROGRESS.FULL_PERCENT)) / PROGRESS.FULL_PERCENT)
    self:drawRect(x, y, width, height, 1, COLOR.BAR_BACKGROUND.r, COLOR.BAR_BACKGROUND.g, COLOR.BAR_BACKGROUND.b)
    if filledWidth > 0 then
        self:drawRect(x, y, filledWidth, height, 1, COLOR.GOOD.r, COLOR.GOOD.g, COLOR.GOOD.b)
    end
    self:drawRectBorder(x, y, width, height, 1, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b)
end

function BetterSavesWindow:describeActivity(activity)
    local percent = activity.progressPercent
    local seconds = nil
    if not percent and BetterSaves.isBusy() then
        seconds = math.floor((getTimestampMs() - activity.changedAtMs) / TIME.MILLISECONDS_PER_SECOND)
    end

    if activity ~= self.describedActivity or activity.text ~= self.describedText or percent ~= self.describedPercent or seconds ~= self.describedSeconds then
        self.describedActivity = activity
        self.describedText = activity.text
        self.describedPercent = percent
        self.describedSeconds = seconds
        if percent then
            self.activityLine = fill(TEXT.PERCENT, math.floor(percent)) .. "  " .. activity.text
        elseif seconds then
            self.activityLine = activity.text .. string.format(IN_BRACKETS, fill(TEXT.SPAN_SECONDS, seconds))
        else
            self.activityLine = activity.text
        end
    end
    return self.activityLine
end

-- The list passes itself as the first argument and draws its next row at the y that comes back.
function BetterSavesWindow.drawBackupRow(list, y, item, isAlternate)
    local row = item.item
    local rowHeight = list.itemheight
    local width = list:getWidth()

    if list.selected == item.index then
        list:drawRect(0, y, width, rowHeight - 1, 0.3, 0.7, 0.35, 0.15)
    elseif list.mouseoverselected == item.index then
        list:drawRect(0, y, width, rowHeight - 1, 0.1, 1, 1, 1)
    end
    list:drawRectBorder(0, y, width, rowHeight - 1, 0.5, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b)

    local leftX = ROW_PADDING * 2
    local rightX = width - SCROLL_BAR_ROOM
    local firstLineY = y + ROW_PADDING
    local secondLineY = firstLineY + FONT_HEIGHT_SMALL + ROW_PADDING

    list:drawText(row.backup.timeText, leftX, firstLineY, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
    list:drawTextRight(row.age, rightX, firstLineY, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)
    list:drawText(row.gameDateLine, leftX, secondLineY, row.color.r, row.color.g, row.color.b, 1, UIFont.Medium)
    list:drawTextRight(row.tag, rightX, secondLineY + FONT_HEIGHT_MEDIUM - FONT_HEIGHT_SMALL, COLOR.MUTED.r, COLOR.MUTED.g, COLOR.MUTED.b, 1, UIFont.Small)

    return y + rowHeight
end

-- The line under the title answers the last thing pressed, so each press begins with this.
function BetterSavesWindow:forgetLastAnswer()
    self.problemText = nil
    self.reportLine = nil
    self.linkLine = nil
end

function BetterSavesWindow:onSavePicked()
    self:forgetLastAnswer()
    self.saveKey = self.savePicker:getOptionData(self.savePicker.selected)
    self:fillList()
end

function BetterSavesWindow:onFinishSetup()
    self:forgetLastAnswer()
    runGuarded("opening the Workshop page", function() openUrl(self.workshopPage) end)
end

function BetterSavesWindow:onCopyLink()
    self:forgetLastAnswer()
    local wasCopied = runGuarded("copying the link", function() Clipboard.setClipboard(self.helperLink) end)
    self.linkLine = wasCopied and { text = TEXT.LINK_COPIED, color = COLOR.GOOD } or { text = LINK_NOT_COPIED_TEXT, color = COLOR.WARNING }
end

function BetterSavesWindow:onWorkshopPage()
    self:forgetLastAnswer()
    runGuarded("opening the mod's page", openPage, self.workshopPage)
end

function BetterSavesWindow:onReportProblem()
    self:forgetLastAnswer()
    local wasCopied = runGuarded("copying the report", function()
        Clipboard.setClipboard(BetterSaves.composeProblemReport(self.saveKey))
    end)
    if not wasCopied then
        self.reportLine = { text = TEXT.REPORT_NOT_COPIED, color = COLOR.WARNING }
        return
    end

    self.reportLine = { text = self.workshopPage and TEXT.REPORT_COPIED or TEXT.REPORT_COPIED_FOR_GITHUB, color = COLOR.GOOD }
    if self.workshopPage then
        runGuarded("opening the page for reports", function() openPage(findReportPage(self.workshopPage)) end)
    end
end

function BetterSavesWindow:onSwitchOn()
    self:forgetLastAnswer()
    local switchedOnCount = 0
    for _, folder in ipairs(self.savesWithoutMod) do
        local succeeded = pcall(switchModOnForSave, folder)
        if succeeded then
            switchedOnCount = switchedOnCount + 1
        end
    end
    self.savesWithoutMod = {}
    self.savesLine = fill(TEXT.SAVES_SWITCHED_ON, switchedOnCount)
end

function BetterSavesWindow:onBackUpNow()
    self:forgetLastAnswer()
    local wasAsked, problem = BetterSaves.backUpNow()
    self.problemText = not wasAsked and problem or nil
end

function BetterSavesWindow:onOpenFolder()
    self:forgetLastAnswer()
    local backup = self:getPickedBackup()
    local wasAsked, problem = BetterSaves.openBackupFolder(self.saveKey, backup and backup.file or "")
    self.problemText = not wasAsked and problem or nil
end

function BetterSavesWindow:onRestorePressed()
    local backup = self:getPickedBackup()
    if not backup or BetterSaves.isBusy() or not isHealthy(BetterSaves.getHealth()) then
        return
    end

    local question = fill(TEXT.CONFIRM_RESTORE, backup.timeText .. " (" .. BetterSaves.describeAge(backup.unixMs) .. ")")
    local text = question .. " <LINE> <LINE> " .. (isAbsent(self.save) and TEXT.CONFIRM_BROUGHT_BACK or TEXT.CONFIRM_KEPT)
    local trouble = BetterSaves.findTrouble(backup)
    if trouble then
        text = text .. " <LINE> <LINE> " .. TROUBLE_LINE_MAP[trouble]
    end
    self:confirm(text, function() return BetterSaves.restore(backup.save, backup.file) end)
end

function BetterSavesWindow:onDeletePressed()
    local save = self.absentSave
    local text = #save.backups == 1 and TEXT.CONFIRM_DELETE_ONLY or fill(TEXT.CONFIRM_DELETE, #save.backups)
    self:confirm(text, function() return BetterSaves.deleteBackups(save.key) end)
end

-- onYes must return whether the helper was asked, and why not when it was not.
function BetterSavesWindow:confirm(text, onYes)
    self:closeConfirmation()
    local screenWidth = getCore():getScreenWidth()
    local screenHeight = getCore():getScreenHeight()
    local dialogWidth = FONT_HEIGHT_SMALL * CONFIRMATION_WIDTH_IN_LINES
    local dialogHeight = FONT_HEIGHT_SMALL * CONFIRMATION_HEIGHT_IN_LINES
    local dialogX = math.floor((screenWidth - dialogWidth) / 2)
    local dialogY = math.floor((screenHeight - dialogHeight) / 2)
    local dialog = ISModalRichText:new(dialogX, dialogY, dialogWidth, dialogHeight, text, true, self, BetterSavesWindow.onConfirmationAnswered)
    dialog.onYes = onYes
    -- The game's own version also ends the pause, even while the pause menu is open.
    dialog.destroy = function()
        dialog:setVisible(false)
        dialog:removeFromUIManager()
    end
    dialog:initialise()
    dialog:addToUIManager()
    dialog:setAlwaysOnTop(true)
    dialog:bringToTop()
    self.confirmation = dialog
end

function BetterSavesWindow:closeConfirmation()
    if self.confirmation then
        pcall(function() self.confirmation:removeFromUIManager() end)
        self.confirmation = nil
    end
end

function BetterSavesWindow:onConfirmationAnswered(button)
    local dialog = self.confirmation
    self.confirmation = nil
    if not dialog or button.internal ~= MODAL_YES then
        return
    end

    self:forgetLastAnswer()
    local wasAsked, problem = dialog.onYes()
    self.problemText = not wasAsked and problem or nil
end

function BetterSavesWindow:close()
    self:closeConfirmation()
    self:setVisible(false)
    self:removeFromUIManager()
    if BetterSavesWindow.instance == self then
        BetterSavesWindow.instance = nil
    end
end

function BetterSavesWindow:new(saveKey, fileToPick, savesWithoutMod)
    savesWithoutMod = savesWithoutMod or {}
    local screenWidth = getCore():getScreenWidth()
    local screenHeight = getCore():getScreenHeight()
    local isInSave = BetterSaves.getLoadedSave() ~= nil
    local savesLine = #savesWithoutMod > 0 and fill(TEXT.SAVES_WITHOUT_MOD, #savesWithoutMod) or nil
    local workshopPage = findWorkshopPage()
    local healthLineMap = describeHealth(workshopPage ~= nil)
    local _, releasedHelperVersion = BetterSaves.getHelperUpdate()
    local updateLineMap = describeUpdates(healthLineMap, releasedHelperVersion)
    local statusWidth = measureStatusWidth(healthLineMap, updateLineMap, workshopPage ~= nil)
    local buttonTitles = { TEXT.BACK_UP_NOW, TEXT.REPORT_PROBLEM, TEXT.OPEN_FOLDER, TEXT.CLOSE, workshopPage and TEXT.WORKSHOP_PAGE }
    local buttonsWidth = measureButtonRow(buttonTitles) + BORDER_SPACING + measureText(describeTotal(WIDEST.BACKUP_COUNT, WIDEST.TOTAL_BYTES))
    local layout = planLayout(isInSave, savesLine, statusWidth, buttonsWidth, screenWidth, screenHeight)
    -- Between two dots the game draws texts blurred.
    local x = math.floor((screenWidth - layout.width) / 2)

    local logoRight = findLogoRight(screenWidth)
    if logoRight and x < logoRight + BORDER_SPACING then
        local roomRight = screenWidth - logoRight - BORDER_SPACING * 2
        if roomRight >= layout.width then
            x = math.floor(logoRight + BORDER_SPACING + (roomRight - layout.width) / 2)
        end
    end

    local window = ISPanel:new(x, math.floor((screenHeight - layout.height) / 2), layout.width, layout.height)
    setmetatable(window, self)
    self.__index = self

    window.backgroundColor = { r = 0, g = 0, b = 0, a = 0.92 }
    window.borderColor = { r = 0.4, g = 0.4, b = 0.4, a = 1 }
    window.moveWithMouse = true
    window.layout = layout
    window.workshopPage = workshopPage
    window.helperLink = releasedHelperVersion and string.format(INSTALLER_LINK, releasedHelperVersion) or RELEASES_PAGE
    window.healthLineMap = healthLineMap
    window.updateLineMap = updateLineMap
    window.saveKey = saveKey
    window.save = nil
    window.absentSave = nil
    window.absenceMinute = -1
    window.absenceLine = nil
    window.absenceColor = nil
    window.bodyOffset = 0
    window.fileToPick = fileToPick
    window.totalLine = nil
    window.totalWidth = 0
    window.totalRightX = 0
    window.shownRevision = -1
    window.agesMinute = -1
    window.health = HEALTH.CHECKING
    window.updateLine = nil
    -- Not nil, which stands for no save, so that a window about no save gets its title too.
    window.titleSaveKey = false
    window.savesWithoutMod = savesWithoutMod
    window.savesLine = savesLine
    window.problemText = nil
    window.reportLine = nil
    window.linkLine = nil
    return window
end

-- With nil for the save, the player picks one in the window.
function BetterSavesWindow.open(saveKey, fileToPick)
    if BetterSavesWindow.instance then
        BetterSavesWindow.instance:close()
    end

    -- This reads files of every save, so it runs once here and never for every frame.
    local savesWithoutMod = {}
    if not BetterSaves.getLoadedSave() then
        runGuarded("looking for saves without the mod", function()
            savesWithoutMod = findSavesWithoutMod()
        end)
    end

    local window = BetterSavesWindow:new(saveKey, fileToPick, savesWithoutMod)
    window:initialise()
    window:addToUIManager()
    window:setAlwaysOnTop(true)
    window:bringToTop()
    BetterSavesWindow.instance = window
    return window
end

local function addCornerButton(mainScreen, anchorButton, title, onClick)
    local width = math.max(anchorButton.width, measureText(title) + BORDER_SPACING * 2)
    local button = ISButton:new(anchorButton.x + anchorButton.width - width, anchorButton.y - BORDER_SPACING - BUTTON_HEIGHT, width, BUTTON_HEIGHT, title, mainScreen, onClick)
    button:initialise()
    button.borderColor = { r = 1, g = 1, b = 1, a = QUIET_BUTTON_OPACITY }
    button.textColor = { r = 1, g = 1, b = 1, a = QUIET_BUTTON_OPACITY }
    button:setAnchorLeft(false)
    button:setAnchorTop(false)
    button:setAnchorRight(true)
    button:setAnchorBottom(true)
    mainScreen:addChild(button)

    -- The game hides its own corner buttons while one of its screens is open, and this one goes with them.
    local setBottomPanelVisible = mainScreen.bottomPanel.setVisible
    mainScreen.bottomPanel.setVisible = function(bottomPanel, isVisible)
        setBottomPanelVisible(bottomPanel, isVisible)
        pcall(function() button:setVisible(isVisible) end)
    end
    return button
end

local function setButtonLook(button, title, color, opacity)
    button:setTitle(title)
    -- Each gets a table of its own, since the game changes the border colour in place.
    button.textColor = { r = color.r, g = color.g, b = color.b, a = opacity }
    button.borderColor = { r = color.r, g = color.g, b = color.b, a = opacity }
end

-- The button keeps the width it is made with, so it has to be made with the widest of its titles.
local function followHealth(button, usualTitle, warningTitleMap)
    local drawButton = button.prerender
    button.prerender = function(self)
        pcall(function()
            local title, color, opacity = usualTitle, COLOR.TEXT, QUIET_BUTTON_OPACITY
            local warningTitle = isWindows() and warningTitleMap[BetterSaves.getHealth()] or nil
            if warningTitle then
                title, color, opacity = warningTitle, COLOR.WARNING, 1
            elseif BetterSavesUpdate.getVersion() then
                title, color, opacity = TEXT.NEW_HELPER_BUTTON, BetterSavesUpdate.TITLE_COLOR, 1
            end
            if title ~= self.shownBetterSavesTitle then
                self.shownBetterSavesTitle = title
                setButtonLook(self, title, color, opacity)
            end
        end)
        drawButton(self)
    end
end

local function addPauseMenuButton()
    local mainScreen = MainScreen and MainScreen.instance
    if not mainScreen or mainScreen.inGame ~= true or mainScreen.betterSavesButton or isClient() then
        return
    end
    local anchorButton = mainScreen.modListDetail or mainScreen.reportBug
    if not anchorButton then
        return
    end

    local widestTitle = findWidestText({ TEXT.PAUSE_MENU_BUTTON, TEXT.NEW_HELPER_BUTTON, TEXT.OFF_TITLE })
    local button = addCornerButton(mainScreen, anchorButton, widestTitle, function()
        runGuarded("opening the Better Saves window", BetterSavesWindow.open, BetterSaves.getLoadedSave())
    end)
    followHealth(button, TEXT.PAUSE_MENU_BUTTON, { [HEALTH.MISSING] = TEXT.OFF_TITLE, [HEALTH.STOPPED] = TEXT.OFF_TITLE })
    mainScreen.betterSavesButton = button
end

local function addMainMenuButton()
    local mainScreen = MainScreen and MainScreen.instance
    if not mainScreen or mainScreen.inGame == true or mainScreen.betterSavesButton then
        return
    end
    local anchorButton = mainScreen.termsOfService or mainScreen.reportBug
    if not anchorButton then
        return
    end

    local widestTitle = findWidestText({ TEXT.MAIN_MENU_BUTTON_SETUP, TEXT.NEW_HELPER_BUTTON, TEXT.OFF_TITLE })
    local button = addCornerButton(mainScreen, anchorButton, widestTitle, function()
        runGuarded("opening the Better Saves window", BetterSavesWindow.open, nil)
    end)
    followHealth(button, MOD_NAME, { [HEALTH.MISSING] = TEXT.MAIN_MENU_BUTTON_SETUP, [HEALTH.STOPPED] = TEXT.OFF_TITLE })
    mainScreen.betterSavesButton = button
end

local function findPickedSaveKey(loadScreen)
    local pickedItem = loadScreen.listbox.items[loadScreen.listbox.selected]
    local save = pickedItem and pickedItem.item
    return save and save.gameMode and save.saveName and save.gameMode .. "/" .. save.saveName or nil
end

local function addLoadScreenButton()
    local mainScreen = MainScreen and MainScreen.instance
    local loadScreen = mainScreen and mainScreen.loadScreen
    if not loadScreen or loadScreen.betterSavesButton or not loadScreen.deleteButton or not loadScreen.listbox then
        return
    end

    local width = measureText(TEXT.LOAD_SCREEN_BUTTON) + BORDER_SPACING * 4
    local button = ISButton:new(loadScreen.deleteButton.x - BORDER_SPACING - width, loadScreen.deleteButton.y, width, BUTTON_HEIGHT, TEXT.LOAD_SCREEN_BUTTON, loadScreen, function()
        local saveKey = findPickedSaveKey(loadScreen)
        if saveKey then
            runGuarded("opening the Better Saves window", BetterSavesWindow.open, saveKey)
        end
    end)
    button:initialise()
    button:instantiate()
    button:setAnchorLeft(false)
    button:setAnchorRight(true)
    button:setAnchorTop(false)
    button:setAnchorBottom(true)
    button.borderColor = { r = 1, g = 1, b = 1, a = 0.1 }
    loadScreen:addChild(button)
    loadScreen.betterSavesButton = button

    -- The game decides in every frame whether Play is shown, and this button follows it.
    local drawLoadScreen = loadScreen.render
    loadScreen.render = function(self)
        drawLoadScreen(self)
        pcall(function() button:setVisible(self.playButton:isVisible()) end)
    end
end

-- The game deletes the picked save in here once the player has said yes, and takes it off its list first.
local function watchDeletedSaves()
    if not LoadGameScreen or LoadGameScreen.hasBetterSavesHook then
        return
    end
    LoadGameScreen.hasBetterSavesHook = true

    local deletePickedSave = LoadGameScreen.onDeleteModalClick
    LoadGameScreen.onDeleteModalClick = function(self, button, ...)
        local saveKey = tryGet(function()
            return button.internal == MODAL_YES and findPickedSaveKey(LoadGameScreen.instance) or nil
        end, nil)
        deletePickedSave(self, button, ...)
        if saveKey then
            runGuarded("noting a deleted game", BetterSaves.noteDeletedSave, saveKey)
        end
    end
end

local function showDeathScreenButton(deathScreen)
    local width = math.max(deathScreen.width, measureText(TEXT.DEATH_BUTTON) + BORDER_SPACING * 2)
    local button = ISButton:new(deathScreen.x + (deathScreen.width - width) / 2, deathScreen.y - BORDER_SPACING - BUTTON_HEIGHT, width, BUTTON_HEIGHT, TEXT.DEATH_BUTTON, deathScreen, function()
        local saveKey = BetterSaves.getLoadedSave()
        local backup = BetterSaves.findBackupToGoBackTo(saveKey)
        runGuarded("opening the Better Saves window", BetterSavesWindow.open, saveKey, backup and backup.file or nil)
    end)
    button:initialise()
    button:instantiate()
    button.backgroundColor.a = 0.8
    button.borderColor.a = 0.3
    button:addToUIManager()
    button:setAlwaysOnTop(true)

    -- Once the character is dead, the game takes the controls from any window that does not ask to keep them.
    pcall(function() button.javaObject:setIgnoreLossControl(true) end)

    -- The death screen can move, and it hides for good once the player starts a new character.
    local drawButton = button.prerender
    button.prerender = function(self)
        local wasAsked, isDeathScreenShown = pcall(function() return deathScreen:isVisible() end)
        if not wasAsked or not isDeathScreenShown then
            self:setVisible(false)
            self:removeFromUIManager()
            return
        end
        self:setX(deathScreen.x + (deathScreen.width - self.width) / 2)
        self:setY(deathScreen.y - BORDER_SPACING - BUTTON_HEIGHT)
        drawButton(self)
    end
    return button
end

local function addDeathScreenButton(player)
    if not BetterSaves.getLoadedSave() or not ISPostDeathUI or not ISPostDeathUI.instance then
        return
    end
    local deathScreen = ISPostDeathUI.instance[player:getPlayerNum()]
    if not deathScreen or deathScreen.hasBetterSavesHook or not deathScreen.buttonExit then
        return
    end
    deathScreen.hasBetterSavesHook = true

    local drawDeathScreen = deathScreen.prerender
    deathScreen.prerender = function(self)
        drawDeathScreen(self)
        if not self.betterSavesButton and self.buttonExit:isVisible() then
            -- Set before the button is made, so a failure is not tried again on every frame.
            self.betterSavesButton = true
            runGuarded("adding the Better Saves button to the death screen", function()
                self.betterSavesButton = showDeathScreenButton(self)
            end)
        end
    end
end

local hasOfferedSetup = false

local function offerSetup()
    -- Only a helper that was never set up opens the window by itself.
    if hasOfferedSetup or BetterSavesWindow.instance or BetterSaves.getHealth() ~= HEALTH.MISSING or not isWindows() then
        return
    end
    local mainScreen = MainScreen and MainScreen.instance
    if not mainScreen or mainScreen.inGame == true or not mainScreen.betterSavesButton or not mainScreen.bottomPanel:isVisible() then
        return
    end
    hasOfferedSetup = true
    BetterSavesWindow.open(nil)
end

local hasReopenedForGoBack = false

-- The game resets its screens on the way back from a save, so a restore under way needs its window again.
local function reopenForGoBack()
    if hasReopenedForGoBack or BetterSavesWindow.instance then
        return
    end
    local saveKey, backupFile = BetterSaves.getGoBackFromSave()
    local mainScreen = MainScreen and MainScreen.instance
    if not saveKey or not mainScreen or mainScreen.inGame == true or not mainScreen.bottomPanel:isVisible() then
        return
    end
    hasReopenedForGoBack = true
    BetterSavesWindow.open(saveKey, backupFile)
    BetterSavesWindow.instance.isReopenedForGoBack = true
end

local function closeWhenSaveLoads()
    local window = BetterSavesWindow.instance
    local activity = BetterSaves.getActivity()
    if window and window.isReopenedForGoBack and activity and activity.isLoadingSave then
        window:close()
    end
end

-- Without a save the game hides Load, and a menu that it built without one has no room for it.
local function showLoadOption(mainScreen)
    local loadOption = mainScreen.loadOption
    if not loadOption or loadOption:isVisible() then
        return
    end
    if not mainScreen.hasSaveFiles then
        mainScreen.hasSaveFiles = true
        local bottomPanel = mainScreen.bottomPanel
        local addedHeight = loadOption:getHeight() + MENU_GROUP_SPACING
        for _, menuOption in pairs(bottomPanel:getChildren()) do
            if menuOption ~= loadOption and menuOption ~= mainScreen.latestSaveOption then
                menuOption:setY(menuOption:getY() + addedHeight)
            end
        end
        bottomPanel:setHeight(bottomPanel:getHeight() + addedHeight)
    end
    loadOption:setVisible(true)
end

-- A list filled anew picks its first save, and a yes to the game's question deletes whichever save is picked by then.
local function refreshLoadScreen(loadScreen)
    local isAskingToDelete = loadScreen.modal and loadScreen.modal:isVisible()
    if not loadScreen:isVisible() or not loadScreen.listbox:isVisible() or isAskingToDelete then
        return
    end
    local pickedItem = loadScreen.listbox.items[loadScreen.listbox.selected]
    loadScreen:setSaveGamesList()
    for index, item in ipairs(loadScreen.listbox.items) do
        if pickedItem and item.text == pickedItem.text then
            loadScreen.listbox.selected = index
        end
    end
end

local lastFollowedActivity = nil

-- The game does not look for a save that a restore brought back.
local function showSaveThatCameBack()
    local activity = BetterSaves.getActivity()
    if not activity or activity == lastFollowedActivity or activity.kind ~= BetterSaves.COMMAND.RESTORE or activity.stage ~= BetterSaves.STAGE.DONE then
        return
    end
    lastFollowedActivity = activity
    local mainScreen = MainScreen and MainScreen.instance
    if not mainScreen or mainScreen.inGame == true then
        return
    end
    showLoadOption(mainScreen)
    refreshLoadScreen(mainScreen.loadScreen)
end

-- The game builds its menu screen anew at the main menu and for every save, so the buttons are added each time.
local function onMainMenuEnter()
    runGuarded("adding the Better Saves button to the main menu", addMainMenuButton)
    runGuarded("adding the Backups button to the Load screen", addLoadScreenButton)
    runGuarded("watching for deleted games", watchDeletedSaves)
end

local function onMainMenuFrame()
    runGuarded("offering to finish the setup", offerSetup)
    runGuarded("showing the go-back at the main menu", reopenForGoBack)
    runGuarded("closing the window of the go-back", closeWhenSaveLoads)
    runGuarded("showing the game that came back", showSaveThatCameBack)
end

local function onGameStart()
    runGuarded("adding the Better Saves button to the pause menu", addPauseMenuButton)
end

local function onPlayerDeath(player)
    runGuarded("adding the Better Saves button to the death screen", addDeathScreenButton, player)
end

if Events.OnMainMenuEnter then
    Events.OnMainMenuEnter.Add(onMainMenuEnter)
end
if Events.OnFETick then
    Events.OnFETick.Add(onMainMenuFrame)
end
Events.OnGameStart.Add(onGameStart)
if Events.OnPlayerDeath then
    Events.OnPlayerDeath.Add(onPlayerDeath)
end
