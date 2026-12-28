-- Without the helper a game looks the same and gets no backups, so a sign in the corner tells the player.
-- It uses none of the game's windows, or a game update that changes those would take the sign away too.

require "BetterSaves/BetterSavesClient"

if not BetterSaves then
    return
end

local LOOK_INTERVAL_MS = 500

local SIGN = {
    -- By then the game has faded in, and a helper that only starts anew is back.
    DELAY_MS = 5000,
    VISIBLE_MS = 15000,
    REPEAT_MS = 600000,
    FADE_IN_MS = 300,
    FADE_OUT_MS = 1500,
    RIGHT = 14,
    -- The game writes its version below.
    BOTTOM = 15,
    BORDER = 1,
    LINE_COUNT = 2,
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
local lastLookMs = 0
local hasDrawingFailed = false

local function describe(health)
    if health == HEALTH.STOPPED then
        return BetterSaves.OFF_TITLE, BetterSaves.describeStart() or TEXT.OPEN_WINDOW
    end
    if health == HEALTH.MISSING then
        return TEXT.NOT_SET_UP, TEXT.OPEN_WINDOW
    end
    return nil
end

local function warnWithoutSign(title, wayBack)
    BetterSaves.warn(title .. ". " .. TEXT.NO_BACKUPS .. " " .. wayBack)
end

local function followHelper(nowMs)
    local title, wayBack = describe(BetterSaves.getHealth())
    if not title or not BetterSaves.getLoadedSave() then
        sign = nil
        nextSignMs = nil
        return
    end

    -- A clock set back must not hold the sign back until the old time comes round again.
    nextSignMs = math.min(nextSignMs or nowMs + SIGN.DELAY_MS, nowMs + SIGN.REPEAT_MS)
    if nowMs < nextSignMs then
        return
    end
    nextSignMs = nowMs + SIGN.REPEAT_MS
    if hasDrawingFailed then
        warnWithoutSign(title, wayBack)
    else
        sign = { title = title, wayBack = wayBack, shownAtMs = nowMs }
    end
end

local function planLayout(title, wayBack)
    local textManager = getTextManager()
    local smallHeight = textManager:getFontHeight(UIFont.Small)
    local mediumHeight = textManager:getFontHeight(UIFont.Medium)
    local padding = math.floor(smallHeight / 2)
    local contentHeight = mediumHeight + smallHeight * SIGN.LINE_COUNT
    local textWidth = math.max(
        textManager:MeasureStringX(UIFont.Medium, title),
        textManager:MeasureStringX(UIFont.Small, TEXT.NO_BACKUPS),
        textManager:MeasureStringX(UIFont.Small, wayBack))

    local spiffo = BetterSavesReminder.RESTING_SPIFFO
    local picture = tryGet(function() return getTexture(spiffo.PATH) end, nil)
    local scale = contentHeight / (spiffo.VISIBLE_BOTTOM - spiffo.VISIBLE_TOP)
    local textX = picture and padding * 2 + math.floor((spiffo.VISIBLE_RIGHT - spiffo.VISIBLE_LEFT) * scale) or padding

    return {
        width = textX + textWidth + padding,
        height = contentHeight + padding * 2,
        versionHeight = smallHeight,
        textX = textX,
        titleY = padding,
        firstLineY = padding + mediumHeight,
        secondLineY = padding + mediumHeight + smallHeight,
        picture = picture,
        pictureX = padding - spiffo.VISIBLE_LEFT * scale,
        pictureY = padding - spiffo.VISIBLE_TOP * scale,
        pictureWidth = spiffo.WIDTH * scale,
        pictureHeight = spiffo.HEIGHT * scale,
    }
end

local function drawBox(x, y, width, height, color, alpha)
    getRenderer():renderPoly(x, y, x + width, y, x + width, y + height, x, y + height, color.r, color.g, color.b, color.a * alpha)
end

local function drawText(font, text, x, y, color, alpha)
    getTextManager():DrawString(font, x, y, text, color.r, color.g, color.b, color.a * alpha)
end

local function drawSign(nowMs)
    local elapsedMs = nowMs - sign.shownAtMs
    if elapsedMs < 0 or elapsedMs >= SIGN.VISIBLE_MS then
        sign = nil
        return
    end

    -- The button there says it already, and the sign would cover it.
    local mainScreen = MainScreen and MainScreen.instance
    if mainScreen and mainScreen.inGame == true and mainScreen:isVisible() then
        return
    end

    sign.layout = sign.layout or planLayout(sign.title, sign.wayBack)
    local layout = sign.layout
    local core = getCore()
    local x = core:getScreenWidth() - SIGN.RIGHT - layout.width
    local y = core:getScreenHeight() - SIGN.BOTTOM - layout.versionHeight - layout.height
    local alpha = math.min(1, elapsedMs / SIGN.FADE_IN_MS, (SIGN.VISIBLE_MS - elapsedMs) / SIGN.FADE_OUT_MS)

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

    drawText(UIFont.Medium, sign.title, x + layout.textX, y + layout.titleY, COLOR.TITLE, alpha)
    drawText(UIFont.Small, TEXT.NO_BACKUPS, x + layout.textX, y + layout.firstLineY, COLOR.LINE, alpha)
    drawText(UIFont.Small, sign.wayBack, x + layout.textX, y + layout.secondLineY, COLOR.LINE, alpha)
end

local function onTick()
    local nowMs = getTimestampMs()
    local sinceLookMs = nowMs - lastLookMs
    if sinceLookMs >= 0 and sinceLookMs < LOOK_INTERVAL_MS then
        return
    end
    lastLookMs = nowMs
    runGuarded("looking whether the helper is off", followHelper, nowMs)
end

local function onDraw()
    if sign and not runGuarded("drawing the sign that the helper is off", drawSign, getTimestampMs()) then
        -- What failed once would fail in every frame, and the plain line needs the least from the game.
        hasDrawingFailed = true
        warnWithoutSign(sign.title, sign.wayBack)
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
