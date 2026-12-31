-- Without the helper a game looks the same and gets no backups, so a sign in the corner tells the player.
-- It uses none of the game's windows, or a game update that changes those would take the sign away too.

require "BetterSaves/BetterSavesClient"
require "BetterSaves/BetterSavesUpdate"

if not BetterSaves or not BetterSavesUpdate then
    return
end

local LOOK_INTERVAL_MS = 500

local SIGN = {
    -- By then the game has faded in, and a helper that only starts anew is back.
    DELAY_MS = 5000,
    REPEAT_MS = 600000,
    WARNING_VISIBLE_MS = 15000,
    NEWS_VISIBLE_MS = 10000,
    FADE_IN_MS = 300,
    FADE_OUT_MS = 1500,
    RIGHT = 14,
    -- The game writes its version below.
    BOTTOM = 15,
    BORDER = 1,
}

local COLOR = {
    BACKGROUND = { r = 0, g = 0, b = 0, a = 0.85 },
    BORDER = { r = 0.4, g = 0.4, b = 0.4, a = 1 },
    TITLE = { r = 1.0, g = 0.6, b = 0.3, a = 1 },
    LINE = { r = 0.9, g = 0.9, b = 0.9, a = 1 },
}

local TEXT = {
    NOT_SET_UP = "Better Saves is not set up",
    NO_BACKUPS = "This game gets no backups.",
    OPEN_WINDOW = "Open Better Saves in the pause menu.",
}

local HEALTH = BetterSaves.HEALTH
local runGuarded = BetterSaves.runGuarded
local tryGet = BetterSaves.tryGet

-- The game's own pictures, with the size of each file and the part of it that shows, in its dots.
BetterSavesReminder = {
    TITLE_COLOR = COLOR.TITLE,
    RESTING_SPIFFO = {
        PATH = "media/ui/survival_guide_spiffo/spiffo_food.png", WIDTH = 246, HEIGHT = 350,
        VISIBLE_LEFT = 15, VISIBLE_TOP = 76, VISIBLE_RIGHT = 234, VISIBLE_BOTTOM = 325,
    },
    PACKING_SPIFFO = {
        PATH = "media/ui/survival_guide_spiffo/spiffo_inventory.png", WIDTH = 246, HEIGHT = 350,
        VISIBLE_LEFT = 10, VISIBLE_TOP = 75, VISIBLE_RIGHT = 239, VISIBLE_BOTTOM = 311,
    },
}

local sign = nil
local nextSignMs = nil
local followedTitle = nil
local lastLookMs = 0
local hasDrawingFailed = false

local function describeWarning(title, wayBack)
    return {
        title = title,
        titleColor = COLOR.TITLE,
        lines = { TEXT.NO_BACKUPS, wayBack },
        spiffo = BetterSavesReminder.RESTING_SPIFFO,
        visibleMs = SIGN.WARNING_VISIBLE_MS,
    }
end

local function describeNews(newVersion)
    return {
        newVersion = newVersion,
        title = BetterSavesUpdate.describe(newVersion),
        titleColor = BetterSavesUpdate.TITLE_COLOR,
        lines = { TEXT.OPEN_WINDOW },
        visibleMs = SIGN.NEWS_VISIBLE_MS,
    }
end

-- Returns what the player has to know, or nil.
local function describe()
    local health = BetterSaves.getHealth()
    if health == HEALTH.STOPPED then
        return describeWarning(BetterSaves.OFF_TITLE, BetterSaves.describeStart() or TEXT.OPEN_WINDOW)
    end
    if health == HEALTH.MISSING then
        return describeWarning(TEXT.NOT_SET_UP, TEXT.OPEN_WINDOW)
    end
    local newVersion = BetterSavesUpdate.getVersion()
    return newVersion and describeNews(newVersion) or nil
end

-- News wait for the button in the pause menu, and only a warning is worth a plain line.
local function warnWithoutSign(message)
    if not message.newVersion then
        BetterSaves.warn(message.title .. ". " .. table.concat(message.lines, " "))
    end
end

local function followHelper(nowMs)
    local message = BetterSaves.getLoadedSave() and describe() or nil
    local title = message and message.title or nil
    if title ~= followedTitle then
        followedTitle = title
        sign = nil
        nextSignMs = nil
    end
    if not message then
        return
    end

    -- A clock set back must not hold the sign back until the old time comes round again.
    nextSignMs = math.min(nextSignMs or nowMs + SIGN.DELAY_MS, nowMs + SIGN.REPEAT_MS)
    if nowMs < nextSignMs then
        return
    end
    nextSignMs = nowMs + SIGN.REPEAT_MS
    if message.newVersion and not BetterSavesUpdate.claimSign(message.newVersion, nowMs) then
        return
    end
    if hasDrawingFailed then
        warnWithoutSign(message)
    else
        message.shownAtMs = nowMs
        sign = message
    end
end

local function planLayout(message)
    local textManager = getTextManager()
    local smallHeight = textManager:getFontHeight(UIFont.Small)
    local mediumHeight = textManager:getFontHeight(UIFont.Medium)
    local padding = math.floor(smallHeight / 2)
    local contentHeight = mediumHeight + smallHeight * #message.lines
    local textWidth = textManager:MeasureStringX(UIFont.Medium, message.title)
    for _, line in ipairs(message.lines) do
        textWidth = math.max(textWidth, textManager:MeasureStringX(UIFont.Small, line))
    end

    local layout = {
        width = textWidth + padding * 2,
        height = contentHeight + padding * 2,
        textX = padding,
        titleY = padding,
        firstLineY = padding + mediumHeight,
        lineHeight = smallHeight,
        -- Only while the helper is on, Spiffo comes to the same corner.
        roomBelow = message.newVersion and BetterSaves.getIndicatorRoom() + padding or 0,
    }

    local spiffo = message.spiffo
    layout.picture = spiffo and tryGet(function() return getTexture(spiffo.PATH) end, nil) or nil
    if layout.picture then
        local scale = contentHeight / (spiffo.VISIBLE_BOTTOM - spiffo.VISIBLE_TOP)
        local pictureRoom = math.floor((spiffo.VISIBLE_RIGHT - spiffo.VISIBLE_LEFT) * scale) + padding
        layout.width = layout.width + pictureRoom
        layout.textX = layout.textX + pictureRoom
        layout.pictureX = padding - spiffo.VISIBLE_LEFT * scale
        layout.pictureY = padding - spiffo.VISIBLE_TOP * scale
        layout.pictureWidth = spiffo.WIDTH * scale
        layout.pictureHeight = spiffo.HEIGHT * scale
    end
    return layout
end

local function drawBox(x, y, width, height, color, alpha)
    getRenderer():renderPoly(x, y, x + width, y, x + width, y + height, x, y + height, color.r, color.g, color.b, color.a * alpha)
end

local function drawText(font, text, x, y, color, alpha)
    getTextManager():DrawString(font, x, y, text, color.r, color.g, color.b, color.a * alpha)
end

local function drawSign(nowMs)
    local elapsedMs = nowMs - sign.shownAtMs
    if elapsedMs < 0 or elapsedMs >= sign.visibleMs then
        sign = nil
        return
    end

    -- The button there says it already, and the sign would cover it.
    local mainScreen = MainScreen and MainScreen.instance
    if mainScreen and mainScreen.inGame == true and mainScreen:isVisible() then
        return
    end

    sign.layout = sign.layout or planLayout(sign)
    local layout = sign.layout
    local core = getCore()
    local x = core:getScreenWidth() - SIGN.RIGHT - layout.width
    local y = core:getScreenHeight() - SIGN.BOTTOM - layout.lineHeight - layout.roomBelow - layout.height
    local alpha = math.min(1, elapsedMs / SIGN.FADE_IN_MS, (sign.visibleMs - elapsedMs) / SIGN.FADE_OUT_MS)

    drawBox(x, y, layout.width, layout.height, COLOR.BACKGROUND, alpha)
    drawBox(x, y, layout.width, SIGN.BORDER, COLOR.BORDER, alpha)
    drawBox(x, y + layout.height - SIGN.BORDER, layout.width, SIGN.BORDER, COLOR.BORDER, alpha)
    drawBox(x, y, SIGN.BORDER, layout.height, COLOR.BORDER, alpha)
    drawBox(x + layout.width - SIGN.BORDER, y, SIGN.BORDER, layout.height, COLOR.BORDER, alpha)

    if layout.picture then
        local left = x + layout.pictureX
        local top = y + layout.pictureY
        local right = left + layout.pictureWidth
        local bottom = top + layout.pictureHeight
        getRenderer():render(layout.picture, left, top, right, top, right, bottom, left, bottom, 1, 1, 1, alpha, nil)
    end

    drawText(UIFont.Medium, sign.title, x + layout.textX, y + layout.titleY, sign.titleColor, alpha)
    for index, line in ipairs(sign.lines) do
        drawText(UIFont.Small, line, x + layout.textX, y + layout.firstLineY + layout.lineHeight * (index - 1), COLOR.LINE, alpha)
    end
end

local function onTick()
    local nowMs = getTimestampMs()
    local sinceLookMs = nowMs - lastLookMs
    if sinceLookMs >= 0 and sinceLookMs < LOOK_INTERVAL_MS then
        return
    end
    lastLookMs = nowMs
    runGuarded("looking what the sign in the corner has to say", followHelper, nowMs)
end

local function onDraw()
    if sign and not runGuarded("drawing the sign in the corner", drawSign, getTimestampMs()) then
        -- What failed once would fail in every frame, and the plain line needs the least from the game.
        hasDrawingFailed = true
        warnWithoutSign(sign)
        sign = nil
    end
end

if Events.OnTickEvenPaused then
    Events.OnTickEvenPaused.Add(onTick)
else
    Events.OnTick.Add(onTick)
end
if Events.OnPostUIDraw then
    Events.OnPostUIDraw.Add(onDraw)
end
