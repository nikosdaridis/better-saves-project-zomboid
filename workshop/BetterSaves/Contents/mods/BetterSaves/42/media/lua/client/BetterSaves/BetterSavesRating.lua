-- A game update that changes what the card needs must cost the card here, never the backups or the game's menus.

require "BetterSaves/BetterSavesWindow"

if not BetterSavesWindow then
    return
end

local FILE_NAME = "BetterSaves/rating.txt"
local TRUE_VALUE = "1"
local FALSE_VALUE = "0"

local MILLISECONDS_PER_MINUTE = 60000
local MILLISECONDS_PER_DAY = 86400000

local RULE = {
    MINUTES_PLAYED = 10,
    PAUSE_AFTER_LATER_MS = 14 * MILLISECONDS_PER_DAY,
    LATER_LIMIT = 2,
    THANKS_VISIBLE_MS = 5000,
}

-- The game raises no tick while it is paused, so a longer step between two ticks was not played.
local LONGEST_FRAME_MS = 1000

local ANSWER = { RATE = "rate", LATER = "later", NEVER = "never" }

local PLAYER_STATE_DEAD = "dead"
-- The word of BackupNaming.cs for a backup made right before a restore.
local WHY_BEFORE_GO_BACK = "prerestore"

local TEXT = {
    BROUGHT_BACK = "Better Saves brought %s back.",
    KEEPS_ONE = "Better Saves keeps 1 backup of your saves.",
    KEEPS_MANY = "Better Saves keeps %s backups of your saves.",
    ASK = "A rating on Steam helps other players find it.",
    RATE = "Rate on Steam",
    RATE_HOVER = "Opens the mod's page on Steam.",
    LATER = "Later",
    LATER_HOVER = "Asks again after a go-back, in two weeks or later.",
    NEVER = "No, thanks",
    NEVER_HOVER = "Never asks again.",
    THANKS = "Thank you!",
    OPEN_IN_STEAM = "The mod's page is open in Steam.",
    OPEN_IN_BROWSER = "The mod's page is open in your browser.",
}

local COLOR = {
    TITLE = { r = 0.9, g = 0.9, b = 0.9 },
    DETAIL = { r = 0.7, g = 0.7, b = 0.7 },
}

-- The size of the file itself, which the game may not have read yet when the card is laid out.
local PICTURE = { PATH = "media/ui/BetterSaves/logo-with-thumb.png", WIDTH = 123, HEIGHT = 139 }

local FONT_HEIGHT_SMALL = getTextManager():getFontHeight(UIFont.Small)
local FONT_HEIGHT_MEDIUM = getTextManager():getFontHeight(UIFont.Medium)
local BUTTON_HEIGHT = BetterSavesWindow.BUTTON_HEIGHT
local BORDER_SPACING = BetterSavesWindow.BORDER_SPACING
local PADDING = math.floor(FONT_HEIGHT_SMALL / 2)
local ROW_GAP = math.floor(FONT_HEIGHT_SMALL / 3)
local LONGEST_TITLE_SHARE_OF_SCREEN = 0.4

local HEALTH = BetterSaves.HEALTH
local runGuarded = BetterSaves.runGuarded
local measureText = BetterSavesWindow.measureText
local fitText = BetterSavesWindow.fitText
local addButton = BetterSavesWindow.addButton

-- The file holds each of these under its name here, once for all saves.
local rating = {
    firstGoBackDay = "",
    isDue = false,
    characterName = "",
    answer = "",
    answerUnixMs = 0,
    laterCount = 0,
    hasFailed = false,
    outcomeUnixMs = 0,
    goBackSave = "",
    goBackUnixMs = 0,
    goBackDay = "",
    goBackMinutes = 0,
}

local function readRating()
    local valueMap = BetterSaves.readValues(FILE_NAME)
    if not valueMap then
        return
    end
    for key, value in pairs(rating) do
        local text = valueMap[key]
        if text and type(value) == "boolean" then
            rating[key] = text == TRUE_VALUE
        elseif text and type(value) == "number" then
            rating[key] = tonumber(text) or value
        elseif text then
            rating[key] = text
        end
    end
end

local function writeRating()
    local lines = {}
    for key, value in pairs(rating) do
        local text = value
        if type(value) == "boolean" then
            text = value and TRUE_VALUE or FALSE_VALUE
        elseif type(value) == "number" then
            text = BetterSaves.toWholeNumberText(value)
        end
        lines[#lines + 1] = key .. "=" .. text
    end
    BetterSaves.writeValues(FILE_NAME, lines)
end

local function hasFinalAnswer()
    return rating.answer == ANSWER.RATE or rating.answer == ANSWER.NEVER
end

-- The game's os.date counts the days in UTC, so the day comes from the calendar.
local function toLocalDay(unixMs)
    local calendar = Calendar.getInstance()
    calendar:setTimeInMillis(unixMs)
    return SimpleDateFormat.new("yyyy-MM-dd", Locale.ENGLISH):format(calendar:getTime())
end

local function noteGoBack(goBack)
    -- A restore that ends once the game is closed is told of at the next start, which can be on another day.
    rating.goBackDay = toLocalDay(goBack.askedUnixMs)
    rating.goBackSave = goBack.save
    rating.goBackUnixMs = goBack.askedUnixMs
    rating.goBackMinutes = 0
    writeRating()
end

function BetterSaves.onOutcome(outcome)
    if hasFinalAnswer() then
        return
    end

    -- Scripts that load anew are told the last outcome again, which must not undo a newer one.
    if outcome.unixMs > rating.outcomeUnixMs then
        local isNews = rating.hasFailed == outcome.hasWorked
        rating.hasFailed = not outcome.hasWorked
        rating.outcomeUnixMs = outcome.unixMs
        if isNews then
            writeRating()
        end
    end

    if outcome.goBack and outcome.hasWorked then
        noteGoBack(outcome.goBack)
    end
end

-- Both names lead to one list of backups, even when a game update spells the game mode another way.
local function isGoBackLoaded()
    local loadedSave = BetterSaves.getLoadedSave()
    return loadedSave ~= nil and BetterSaves.getBackups(loadedSave) == BetterSaves.getBackups(rating.goBackSave)
end

local function findRescuedCharacter()
    local characterName = BetterSaves.getCharacter()
    for _, backup in ipairs(BetterSaves.getBackups(rating.goBackSave)) do
        if backup.why == WHY_BEFORE_GO_BACK then
            local isOfThisGoBack = backup.unixMs >= rating.goBackUnixMs
            local wasDead = backup.playerState == PLAYER_STATE_DEAD and backup.characterName == characterName
            return isOfThisGoBack and wasDead and characterName or ""
        end
    end
    return ""
end

local function completeGoBack()
    rating.characterName = findRescuedCharacter()
    if rating.laterCount > 0 then
        rating.isDue = rating.isDue or rating.goBackUnixMs - rating.answerUnixMs >= RULE.PAUSE_AFTER_LATER_MS
    elseif rating.firstGoBackDay == "" then
        rating.firstGoBackDay = rating.goBackDay
    elseif rating.firstGoBackDay ~= rating.goBackDay then
        rating.isDue = true
    end
    rating.goBackSave = ""
end

local function notePlayedMinute()
    if not isGoBackLoaded() then
        return
    end
    rating.goBackMinutes = rating.goBackMinutes + 1
    if rating.goBackMinutes >= RULE.MINUTES_PLAYED then
        completeGoBack()
    end
    writeRating()
end

local function noteDeath()
    if isGoBackLoaded() then
        rating.goBackSave = ""
        writeRating()
    end
end

local function noteAnswer(answer)
    rating.answer = answer
    rating.answerUnixMs = getTimestampMs()
    rating.isDue = false
    if hasFinalAnswer() then
        rating.goBackSave = ""
    end
    writeRating()
end

local workshopPage = nil
local hasLookedForWorkshopPage = false

local function findWorkshopPage()
    if not hasLookedForWorkshopPage then
        hasLookedForWorkshopPage = true
        workshopPage = BetterSavesWindow.findWorkshopPage()
    end
    return workshopPage
end

BetterSavesRatingCard = ISPanel:derive("BetterSavesRatingCard")
BetterSavesRatingCard.instance = nil

local thanks = nil

function BetterSavesRatingCard:createChildren()
    if not self.content.isQuestion then
        return
    end

    local buttonY = self.height - PADDING - BUTTON_HEIGHT
    self.rateButton = addButton(self, self.textX, buttonY, TEXT.RATE, BetterSavesRatingCard.onRate)
    self.rateButton:enableAcceptColor()
    self.rateButton:setTooltip(TEXT.RATE_HOVER)
    self.neverButton = addButton(self, 0, buttonY, TEXT.NEVER, BetterSavesRatingCard.onNever)
    self.neverButton:setX(self.width - PADDING - self.neverButton.width)
    self.neverButton:setTooltip(TEXT.NEVER_HOVER)
    if rating.laterCount < RULE.LATER_LIMIT then
        self.laterButton = addButton(self, 0, buttonY, TEXT.LATER, BetterSavesRatingCard.onLater)
        self.laterButton:setX(self.neverButton.x - BORDER_SPACING - self.laterButton.width)
        self.laterButton:setTooltip(TEXT.LATER_HOVER)
    end
end

function BetterSavesRatingCard:prerender()
    ISPanel.prerender(self)
    runGuarded("drawing the card that asks for a rating", BetterSavesRatingCard.drawContent, self)
end

function BetterSavesRatingCard:drawContent()
    if self.picture then
        self:drawTextureScaledAspect(self.picture, PADDING, PADDING, self.pictureWidth, self.pictureHeight, 1, 1, 1, 1)
    end
    self:drawText(self.content.title, self.textX, PADDING, COLOR.TITLE.r, COLOR.TITLE.g, COLOR.TITLE.b, 1, UIFont.Medium)
    self:drawText(self.content.detail, self.textX, PADDING + FONT_HEIGHT_MEDIUM, COLOR.DETAIL.r, COLOR.DETAIL.g, COLOR.DETAIL.b, 1, UIFont.Small)
end

function BetterSavesRatingCard:onRate()
    noteAnswer(ANSWER.RATE)
    local isInSteam = false
    local hasOpened = runGuarded("opening the mod's page to rate it", function()
        isInSteam = BetterSavesWindow.openPage(findWorkshopPage())
    end)
    if hasOpened then
        thanks = { title = TEXT.THANKS, detail = isInSteam and TEXT.OPEN_IN_STEAM or TEXT.OPEN_IN_BROWSER, sinceMs = getTimestampMs() }
    end
end

function BetterSavesRatingCard:onLater()
    rating.laterCount = rating.laterCount + 1
    noteAnswer(ANSWER.LATER)
end

function BetterSavesRatingCard:onNever()
    noteAnswer(ANSWER.NEVER)
end

local function loadPicture()
    local picture = nil
    runGuarded("loading the picture of the card", function()
        -- The game smooths a picture at another size than its own only when it was loaded between these two.
        useTextureFiltering(true)
        picture = getTexture(PICTURE.PATH)
        useTextureFiltering(false)
    end)
    return picture
end

function BetterSavesRatingCard:new(content)
    local contentHeight = FONT_HEIGHT_MEDIUM + FONT_HEIGHT_SMALL
    local buttonsWidth = 0
    if content.isQuestion then
        contentHeight = contentHeight + ROW_GAP + BUTTON_HEIGHT
        buttonsWidth = BetterSavesWindow.measureButtonRow({ TEXT.RATE, TEXT.LATER, TEXT.NEVER })
    end
    local pictureWidth = math.floor(contentHeight * PICTURE.WIDTH / PICTURE.HEIGHT + 0.5)
    local textX = PADDING + pictureWidth + PADDING
    local textWidth = math.max(measureText(content.title, UIFont.Medium), measureText(content.detail), buttonsWidth)

    local card = ISPanel:new(0, 0, textX + textWidth + PADDING, PADDING + contentHeight + PADDING)
    setmetatable(card, self)
    self.__index = self

    card.backgroundColor = { r = 0, g = 0, b = 0, a = 0.92 }
    card.borderColor = { r = 0.4, g = 0.4, b = 0.4, a = 1 }
    card.content = content
    card.textX = textX
    card.picture = loadPicture()
    card.pictureWidth = pictureWidth
    card.pictureHeight = contentHeight
    return card
end

local function describeRescue()
    -- A long name is cut, so that the card stays clear of the game's menu on the left.
    local titleWidth = math.max(measureText(TEXT.KEEPS_ONE, UIFont.Medium), math.floor(getCore():getScreenWidth() * LONGEST_TITLE_SHARE_OF_SCREEN))
    local nameWidth = titleWidth - measureText(string.format(TEXT.BROUGHT_BACK, ""), UIFont.Medium)
    return string.format(TEXT.BROUGHT_BACK, fitText(rating.characterName, nameWidth, UIFont.Medium))
end

local function describeBackups()
    local backupCount = 0
    for _, save in ipairs(BetterSaves.getSaves()) do
        backupCount = backupCount + #save.backups
    end
    if backupCount == 0 then
        return nil
    end
    return backupCount == 1 and TEXT.KEEPS_ONE or string.format(TEXT.KEEPS_MANY, BetterSaves.toWholeNumberText(backupCount))
end

local function describeQuestion()
    local title = rating.characterName ~= "" and describeRescue() or describeBackups()
    return title and { title = title, detail = TEXT.ASK, isQuestion = true } or nil
end

-- A controller cannot reach a button in the corner of the menu.
local function isControllerInUse()
    return JoypadState.getMainMenuJoypad() ~= nil
end

local function mayAsk()
    if not rating.isDue or rating.hasFailed then
        return false
    end
    if BetterSaves.getHealth() ~= HEALTH.PROTECTED or BetterSaves.isGoingBack() or isControllerInUse() then
        return false
    end
    local _, isDead = BetterSaves.getCharacter()
    return not isDead and findWorkshopPage() ~= nil
end

local function findContent(mainScreen, card)
    local menuButton = mainScreen.betterSavesButton
    if not menuButton or not menuButton:isVisible() or not mainScreen:isVisible() then
        return nil
    end
    if thanks then
        return thanks
    end
    if not mayAsk() then
        return nil
    end
    return card and card.content.isQuestion and card.content or describeQuestion()
end

-- Returns where the open panel of the mod Mod Update and Alert System begins, or nil.
local function findNewsPanelTop(mainScreen)
    local panel = mainScreen.alertSystem
    if not panel or panel.collapsed or not panel:isVisible() then
        return nil
    end
    -- Its picture can be higher than the panel.
    local pictureHeight = panel.spiffoTexture and panel.spiffoTexture:getHeight() or 0
    return panel.y + math.min(0, panel.height - pictureHeight)
end

local function placeCard(card, mainScreen)
    local menuButton = mainScreen.betterSavesButton
    local floorY = menuButton.y
    local wasRead, newsPanelTop = pcall(findNewsPanelTop, mainScreen)
    if wasRead and newsPanelTop then
        floorY = math.min(floorY, newsPanelTop)
    end
    card:setX(menuButton.x + menuButton.width - card.width)
    card:setY(math.max(BORDER_SPACING, math.floor(floorY) - BORDER_SPACING - card.height))
end

local function addCard(content, mainScreen)
    local card = BetterSavesRatingCard:new(content)
    card:initialise()
    mainScreen:addChild(card)
    BetterSavesRatingCard.instance = card
    return card
end

local function removeCard()
    local card = BetterSavesRatingCard.instance
    BetterSavesRatingCard.instance = nil
    if card then
        -- A hover text goes when its button is hidden, but not when the button is only taken away.
        card:setVisible(false)
        card.parent:removeChild(card)
    end
end

local function followMenu()
    local mainScreen = MainScreen and MainScreen.instance
    if not mainScreen then
        return
    end

    local thankedMs = thanks and getTimestampMs() - thanks.sinceMs or 0
    if thankedMs < 0 or thankedMs >= RULE.THANKS_VISIBLE_MS then
        thanks = nil
    end

    local card = BetterSavesRatingCard.instance
    local content = findContent(mainScreen, card)
    -- The game builds its menu screen anew, and a card on the old one is gone with it.
    if card and (card.content ~= content or card.parent ~= mainScreen) then
        removeCard()
        card = nil
    end
    if content then
        placeCard(card or addCard(content, mainScreen), mainScreen)
    end
end

local hasGivenUp = false

local function onMenuFrame()
    if hasGivenUp or not (rating.isDue or BetterSavesRatingCard.instance) then
        return
    end
    if not runGuarded("showing the card that asks for a rating", followMenu) then
        -- What failed once would fail in every frame.
        hasGivenUp = true
        pcall(removeCard)
    end
end

local playedMs = 0
local lastTickMs = 0

local function onTick()
    local nowMs = getTimestampMs()
    local passedMs = nowMs - lastTickMs
    lastTickMs = nowMs
    if rating.goBackSave == "" or passedMs < 0 or passedMs > LONGEST_FRAME_MS then
        return
    end

    playedMs = playedMs + passedMs
    if playedMs >= MILLISECONDS_PER_MINUTE then
        playedMs = 0
        runGuarded("counting the minutes played after a go-back", notePlayedMinute)
    end
end

local function onPlayerDeath()
    if rating.goBackSave ~= "" then
        runGuarded("noting a death after a go-back", noteDeath)
    end
end

runGuarded("reading what was answered about the rating", readRating)

Events.OnTick.Add(onTick)
if Events.OnTickEvenPaused then
    Events.OnTickEvenPaused.Add(onMenuFrame)
end
if Events.OnFETick then
    Events.OnFETick.Add(onMenuFrame)
end
if Events.OnPlayerDeath then
    Events.OnPlayerDeath.Add(onPlayerDeath)
end
