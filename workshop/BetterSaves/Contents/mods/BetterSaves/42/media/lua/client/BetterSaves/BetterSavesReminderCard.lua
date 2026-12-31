-- Stands in the main menu while the helper is off or a newer one is out, until the player hides it.

require "BetterSaves/BetterSavesCard"
require "BetterSaves/BetterSavesReminder"

if not BetterSavesCard or not BetterSavesReminder then
    return
end

local ON_VISIBLE_MS = 5000

local TEXT = {
    NO_BACKUPS = "Your games get no backups.",
    PRESS_BUTTON = "Press the button below.",
    HIDE = "Hide",
    ON = "Better Saves is on",
    BACKS_UP = "It backs up your games while you play.",
}

local ON_COLOR = { r = 0.55, g = 0.95, b = 0.55 }

local HEALTH = BetterSaves.HEALTH
local runGuarded = BetterSaves.runGuarded

BetterSavesReminderCard = BetterSavesCard:derive("BetterSavesReminderCard")
BetterSavesReminderCard.instance = nil

local isWarningHidden = false
local onSinceMs = 0

function BetterSavesReminderCard:createChildren()
    if self.content.hide then
        self.hideButton = BetterSavesWindow.addButton(self, 0, self.buttonBesideTitleY, TEXT.HIDE, BetterSavesReminderCard.onHide)
        self.hideButton:setX(self.width - BetterSavesCard.PADDING - self.hideButton.width)
    end
end

function BetterSavesReminderCard:onHide()
    self.content.hide()
end

function BetterSavesReminderCard:new(content)
    return BetterSavesCard.new(self, content, content.lines, content.picture, {}, content.hide and TEXT.HIDE or nil)
end

local function describeOff()
    return {
        isOff = true,
        hide = function() isWarningHidden = true end,
        title = BetterSaves.OFF_TITLE,
        titleColor = BetterSavesReminder.TITLE_COLOR,
        lines = { TEXT.NO_BACKUPS, BetterSaves.describeStart() or TEXT.PRESS_BUTTON },
        picture = BetterSavesReminder.RESTING_SPIFFO,
    }
end

local function describeOn()
    return { isOn = true, title = TEXT.ON, titleColor = ON_COLOR, lines = { TEXT.BACKS_UP }, picture = BetterSavesReminder.PACKING_SPIFFO }
end

local function describeNews(newVersion)
    return {
        isNews = true,
        hide = BetterSavesUpdate.hide,
        title = BetterSavesUpdate.describe(newVersion),
        titleColor = BetterSavesUpdate.TITLE_COLOR,
        lines = { TEXT.PRESS_BUTTON },
    }
end

local function findContent(nowMs)
    local health = BetterSaves.getHealth()
    local content = BetterSavesReminderCard.instance and BetterSavesReminderCard.instance.content or {}
    if health == HEALTH.STOPPED then
        if isWarningHidden then
            return nil
        end
        return content.isOff and content or describeOff()
    end
    if content.isOff then
        onSinceMs = nowMs
        return health == HEALTH.PROTECTED and describeOn() or nil
    end
    local onMs = nowMs - onSinceMs
    if content.isOn and onMs >= 0 and onMs < ON_VISIBLE_MS then
        return content
    end
    local newVersion = BetterSavesUpdate.getVersion()
    -- The window has the news too, and covers a part of the card.
    if not newVersion or BetterSavesWindow.instance then
        return nil
    end
    return content.isNews and content or describeNews(newVersion)
end

local function followMenu()
    local mainScreen = MainScreen and MainScreen.instance
    if mainScreen and mainScreen.inGame ~= true then
        local content = BetterSavesCard.hasPlace(BetterSavesReminderCard, mainScreen) and findContent(getTimestampMs()) or nil
        BetterSavesCard.show(BetterSavesReminderCard, content, mainScreen)
    end
end

local hasGivenUp = false

local function onMenuFrame()
    if not hasGivenUp and not runGuarded("showing the card about the helper", followMenu) then
        -- What failed once would fail in every frame.
        hasGivenUp = true
        pcall(BetterSavesCard.remove, BetterSavesReminderCard)
    end
end

if Events.OnFETick then
    Events.OnFETick.Add(onMenuFrame)
end
