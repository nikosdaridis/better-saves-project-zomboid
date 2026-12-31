-- A card stands on the Better Saves button in the corner of the game's menus, where only one has room.

require "BetterSaves/BetterSavesWindow"

if not BetterSavesWindow then
    return
end

local COLOR = {
    TITLE = { r = 0.9, g = 0.9, b = 0.9 },
    LINE = { r = 0.7, g = 0.7, b = 0.7 },
}

local FONT_HEIGHT_SMALL = getTextManager():getFontHeight(UIFont.Small)
local FONT_HEIGHT_MEDIUM = getTextManager():getFontHeight(UIFont.Medium)
local BUTTON_HEIGHT = BetterSavesWindow.BUTTON_HEIGHT
local BORDER_SPACING = BetterSavesWindow.BORDER_SPACING
local PADDING = math.floor(FONT_HEIGHT_SMALL / 2)
local ROW_GAP = math.floor(FONT_HEIGHT_SMALL / 3)

local runGuarded = BetterSaves.runGuarded
local measureText = BetterSavesWindow.measureText

-- A class made from this one keeps its card in its own instance.
BetterSavesCard = ISPanel:derive("BetterSavesCard")
BetterSavesCard.PADDING = PADDING

local shownCard = nil

local function round(number)
    return math.floor(number + 0.5)
end

local function loadPicture(path)
    local picture = nil
    runGuarded("loading the picture of a card", function()
        -- The game smooths a picture at another size than its own only when it was loaded between these two.
        useTextureFiltering(true)
        picture = getTexture(path)
        useTextureFiltering(false)
    end)
    return picture
end

function BetterSavesCard:prerender()
    ISPanel.prerender(self)
    runGuarded("drawing a card", BetterSavesCard.drawContent, self)
end

function BetterSavesCard:drawContent()
    if self.picture then
        self:drawTextureScaledAspect(self.picture, self.pictureX, self.pictureY, self.pictureWidth, self.pictureHeight, 1, 1, 1, 1)
    end
    local titleColor = self.content.titleColor or COLOR.TITLE
    self:drawText(self.content.title, self.textX, PADDING, titleColor.r, titleColor.g, titleColor.b, 1, UIFont.Medium)
    for index, line in ipairs(self.lines) do
        local lineY = PADDING + FONT_HEIGHT_MEDIUM + FONT_HEIGHT_SMALL * (index - 1)
        self:drawText(line, self.textX, lineY, COLOR.LINE.r, COLOR.LINE.g, COLOR.LINE.b, 1, UIFont.Small)
    end
end

-- The content has a title and may have a titleColor, and a picture names the size of its file and the part of it that shows,
-- since the game may not have read the file yet when the card is laid out. The picture and the button beside the title may be nil.
function BetterSavesCard:new(content, lines, picture, buttonTitles, buttonBesideTitle)
    local contentHeight = FONT_HEIGHT_MEDIUM + FONT_HEIGHT_SMALL * #lines
    local textWidth = measureText(content.title, UIFont.Medium)
    if buttonBesideTitle then
        textWidth = textWidth + BORDER_SPACING + BetterSavesWindow.measureButtonRow({ buttonBesideTitle })
    end
    for _, line in ipairs(lines) do
        textWidth = math.max(textWidth, measureText(line))
    end
    if #buttonTitles > 0 then
        contentHeight = contentHeight + ROW_GAP + BUTTON_HEIGHT
        textWidth = math.max(textWidth, BetterSavesWindow.measureButtonRow(buttonTitles))
    end

    local pictureScale = picture and contentHeight / (picture.VISIBLE_BOTTOM - picture.VISIBLE_TOP) or 0
    local textX = picture and PADDING + round((picture.VISIBLE_RIGHT - picture.VISIBLE_LEFT) * pictureScale) + PADDING or PADDING
    local card = ISPanel:new(0, 0, textX + textWidth + PADDING, PADDING + contentHeight + PADDING)
    setmetatable(card, self)
    self.__index = self

    card.backgroundColor = { r = 0, g = 0, b = 0, a = 0.92 }
    card.borderColor = { r = 0.4, g = 0.4, b = 0.4, a = 1 }
    card.content = content
    card.lines = lines
    card.textX = textX
    card.buttonY = card.height - PADDING - BUTTON_HEIGHT
    card.buttonBesideTitleY = PADDING + math.floor((FONT_HEIGHT_MEDIUM - BUTTON_HEIGHT) / 2)
    if picture then
        card.picture = loadPicture(picture.PATH)
        card.pictureX = PADDING - round(picture.VISIBLE_LEFT * pictureScale)
        card.pictureY = PADDING - round(picture.VISIBLE_TOP * pictureScale)
        card.pictureWidth = round(picture.WIDTH * pictureScale)
        card.pictureHeight = round(picture.HEIGHT * pictureScale)
    end
    return card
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

local function addCard(cardClass, content, mainScreen)
    local card = cardClass:new(content)
    card:initialise()
    mainScreen:addChild(card)
    cardClass.instance = card
    shownCard = card
    return card
end

-- Returns whether the menu shows its Better Saves button and no card of another class stands on it.
function BetterSavesCard.hasPlace(cardClass, mainScreen)
    local menuButton = mainScreen.betterSavesButton
    if not menuButton or not menuButton:isVisible() or not mainScreen:isVisible() then
        return false
    end
    return shownCard == nil or shownCard == cardClass.instance
end

function BetterSavesCard.remove(cardClass)
    local card = cardClass.instance
    cardClass.instance = nil
    if card then
        shownCard = nil
        -- A hover text goes when its button is hidden, but not when the button is only taken away.
        card:setVisible(false)
        card.parent:removeChild(card)
    end
end

-- Runs in every frame of a menu, with nil for no card. The same content keeps its card, so it must be the same table.
function BetterSavesCard.show(cardClass, content, mainScreen)
    local card = cardClass.instance
    -- The game builds its menu screen anew, and a card on the old one is gone with it.
    if card and (card.content ~= content or card.parent ~= mainScreen) then
        BetterSavesCard.remove(cardClass)
        card = nil
    end
    if content then
        placeCard(card or addCard(cardClass, content, mainScreen), mainScreen)
    end
end
