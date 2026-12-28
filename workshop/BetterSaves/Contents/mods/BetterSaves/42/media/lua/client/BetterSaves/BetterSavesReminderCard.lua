-- Stands in the main menu while the helper is off, until the player hides it or the helper is back.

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

local isHidden = false
local onSinceMs = 0

function BetterSavesReminderCard:createChildren()
    if self.content.isOff then
        self.hideButton = BetterSavesWindow.addButton(self, 0, self.buttonBesideTitleY, TEXT.HIDE, BetterSavesReminderCard.onHide)
        self.hideButton:setX(self.width - BetterSavesCard.PADDING - self.hideButton.width)
    end
end

function BetterSavesReminderCard:onHide()
    isHidden = true
end

function BetterSavesReminderCard:new(content)
    return BetterSavesCard.new(self, content, content.lines, content.picture, {}, content.isOff and TEXT.HIDE or nil)
end

local function describeOff()
    return {
        isOff = true,
        title = BetterSaves.OFF_TITLE,
        titleColor = BetterSavesReminder.TITLE_COLOR,
        lines = { TEXT.NO_BACKUPS, BetterSaves.describeStart() or TEXT.PRESS_BUTTON },
        picture = BetterSavesReminder.RESTING_SPIFFO,
    }
end

local function describeOn()
    return { title = TEXT.ON, titleColor = ON_COLOR, lines = { TEXT.BACKS_UP }, picture = BetterSavesReminder.PACKING_SPIFFO }
end

local function findContent(nowMs)
    local health = BetterSaves.getHealth()
    local content = BetterSavesReminderCard.instance and BetterSavesReminderCard.instance.content
    if health == HEALTH.STOPPED then
        if isHidden then
            return nil
        end
        return content and content.isOff and content or describeOff()
    end
    if content and content.isOff then
        onSinceMs = nowMs
        return health == HEALTH.PROTECTED and describeOn() or nil
    end
    local shownMs = nowMs - onSinceMs
    return shownMs >= 0 and shownMs < ON_VISIBLE_MS and content or nil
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
    if not hasGivenUp and not runGuarded("showing the card that the helper is off", followMenu) then
        -- What failed once would fail in every frame.
        hasGivenUp = true
        pcall(BetterSavesCard.remove, BetterSavesReminderCard)
    end
end

if Events.OnFETick then
    Events.OnFETick.Add(onMenuFrame)
end
