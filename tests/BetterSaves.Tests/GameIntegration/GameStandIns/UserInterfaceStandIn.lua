-- Stands in for the game's own controls and screens, as far as the mod's window uses them.

TestUi = {
    openElements = {},
    drawnTexts = {},
    drawnRects = {},
    drawnPictures = {},
    drawings = {},
    openedPages = {},
    overlayPages = {},
    clipboardText = nil,
    saves = {},
    savefileWrites = {},
    isWindows = true,
    isSteamOverlayEnabled = false,
    isTextureFilteringOn = false,
    mainMenuJoypad = nil,
    workshopId = "1234567890",
}

-- ModScriptHost fills TestUiSettings before it loads this file.
local settings = TestUiSettings or {}
local FONT_HEIGHT_MAP = settings.fontHeightMap or { Small = 16, Medium = 16 }
local CHARACTER_WIDTH_MAP = settings.characterWidthMap or {}
local FONT_HEIGHT = FONT_HEIGHT_MAP.Small
local CHARACTER_WIDTH = 7
local SCREEN_WIDTH = settings.screenWidth or 1920
local SCREEN_HEIGHT = settings.screenHeight or 1080
local DEFAULT_FONT = "Small"

local function measureText(font, text)
    local characterWidths = CHARACTER_WIDTH_MAP[font or DEFAULT_FONT]
    if not characterWidths then
        return #text * CHARACTER_WIDTH
    end
    local width = 0
    for index = 1, #text do
        -- MoonSharp has this one of its own, since its string.byte knows no letters above 255.
        width = width + (characterWidths[string.unicode(text, index)] or 0)
    end
    return width
end

local function findScreenPosition(element)
    local x = 0
    local y = 0
    local current = element
    while current do
        x = x + (current.x or 0)
        y = y + (current.y or 0)
        current = current.parent
    end
    return x, y
end

local function recordDrawing(element, drawing)
    local elementX, elementY = findScreenPosition(element)
    drawing.x = elementX + drawing.x
    drawing.y = elementY + drawing.y
    drawing.ownerType = element.Type
    drawing.ownerX = elementX
    drawing.ownerY = elementY
    drawing.ownerWidth = element.width
    drawing.ownerHeight = element.height
    TestUi.drawings[#TestUi.drawings + 1] = drawing
end

local function recordText(element, text, x, y, red, green, blue, alpha, font)
    local textFont = font or DEFAULT_FONT
    recordDrawing(element, {
        kind = "text", text = text, font = textFont, x = x, y = y,
        width = measureText(textFont, text), height = FONT_HEIGHT_MAP[textFont] or FONT_HEIGHT,
        red = red, green = green, blue = blue, alpha = alpha,
    })
end

ISBaseObject = {}
ISBaseObject.Type = "ISBaseObject"

function ISBaseObject:derive(typeName)
    local derived = {}
    setmetatable(derived, self)
    self.__index = self
    derived.Type = typeName
    return derived
end

ISUIElement = ISBaseObject:derive("ISUIElement")

function ISUIElement:new(x, y, width, height)
    local element = {}
    setmetatable(element, self)
    self.__index = self
    element.x = x
    element.y = y
    element.width = width
    element.height = height
    element.visible = true
    element.children = {}
    return element
end

function ISUIElement:initialise()
end

function ISUIElement:instantiate()
    if self.javaObject then
        return
    end
    self.javaObject = { setIgnoreLossControl = function() end }
    self:createChildren()
end

function ISUIElement:createChildren()
end

function ISUIElement:addChild(child)
    if not self.javaObject then
        self:instantiate()
    end
    if not child.javaObject then
        child:instantiate()
    end
    child.parent = self
    self.children[#self.children + 1] = child
end

function ISUIElement:removeChild(child)
    for index, element in ipairs(self.children) do
        if element == child then
            table.remove(self.children, index)
            return
        end
    end
end

function ISUIElement:addToUIManager()
    self:instantiate()
    TestUi.openElements[#TestUi.openElements + 1] = self
end

function ISUIElement:removeFromUIManager()
    for index, element in ipairs(TestUi.openElements) do
        if element == self then
            table.remove(TestUi.openElements, index)
            return
        end
    end
end

function ISUIElement:setVisible(isVisible)
    self.visible = isVisible
end

function ISUIElement:isVisible()
    return self.visible
end

function ISUIElement:getWidth()
    return self.width
end

function ISUIElement:getHeight()
    return self.height
end

function ISUIElement:getY()
    return self.y
end

function ISUIElement:getChildren()
    return self.children
end

function ISUIElement:setX(x)
    self.x = x
end

function ISUIElement:setY(y)
    self.y = y
end

function ISUIElement:setWidth(width)
    self.width = width
end

function ISUIElement:setHeight(height)
    self.height = height
end

function ISUIElement:setAnchorLeft()
end

function ISUIElement:setAnchorRight()
end

function ISUIElement:setAnchorTop()
end

function ISUIElement:setAnchorBottom()
end

function ISUIElement:setAlwaysOnTop()
end

function ISUIElement:bringToTop()
end

function ISUIElement:prerender()
end

function ISUIElement:render()
end

function ISUIElement:drawText(text, x, y, red, green, blue, alpha, font)
    TestUi.drawnTexts[#TestUi.drawnTexts + 1] = text
    recordText(self, text, x, y, red, green, blue, alpha, font)
end

-- The game draws such a text so that it ends at x.
function ISUIElement:drawTextRight(text, x, y, red, green, blue, alpha, font)
    TestUi.drawnTexts[#TestUi.drawnTexts + 1] = text
    recordText(self, text, x - measureText(font or DEFAULT_FONT, text), y, red, green, blue, alpha, font)
end

function ISUIElement:drawTextureScaledAspect(texture, x, y, width, height)
    TestUi.drawnPictures[#TestUi.drawnPictures + 1] = texture.path
    recordDrawing(self, { kind = "picture", path = texture.path, x = x, y = y, width = width, height = height })
end

-- The game takes the opacity of a rectangle before its colour.
function ISUIElement:drawRect(x, y, width, height, alpha, red, green, blue)
    TestUi.drawnRects[#TestUi.drawnRects + 1] = { x = x, y = y, width = width, height = height }
    recordDrawing(self, { kind = "rect", x = x, y = y, width = width, height = height, red = red, green = green, blue = blue, alpha = alpha })
end

function ISUIElement:drawRectBorder(x, y, width, height, alpha, red, green, blue)
    recordDrawing(self, { kind = "border", x = x, y = y, width = width, height = height, red = red, green = green, blue = blue, alpha = alpha })
end

-- In the game's order, an element draws first and then what it holds.
function ISUIElement:drawFrame()
    if not self.visible then
        return
    end
    self:prerender()
    for _, child in ipairs(self.children) do
        child:drawFrame()
    end
    self:render()
end

ISPanel = ISUIElement:derive("ISPanel")

function ISPanel:new(x, y, width, height)
    local panel = ISUIElement:new(x, y, width, height)
    setmetatable(panel, self)
    self.__index = self
    panel.backgroundColor = { r = 0, g = 0, b = 0, a = 0.5 }
    panel.borderColor = { r = 0.4, g = 0.4, b = 0.4, a = 1 }
    panel.moveWithMouse = false
    return panel
end

ISButton = ISPanel:derive("ISButton")

function ISButton:new(x, y, width, height, title, clickTarget, onClick)
    local button = ISPanel:new(x, y, width, height)
    setmetatable(button, self)
    self.__index = self
    button.title = title
    button.target = clickTarget
    button.onclick = onClick
    button.enable = true
    button.textColor = { r = 1, g = 1, b = 1, a = 1 }
    return button
end

function ISButton:setEnable(isEnabled)
    self.enable = isEnabled
end

function ISButton:isEnabled()
    return self.enable
end

function ISButton:setTitle(title)
    self.title = title
end

function ISButton:enableAcceptColor()
    self.hasAcceptColor = true
end

function ISButton:setTooltip(tooltip)
    self.tooltip = tooltip
end

function ISButton:forceClick()
    if not self.visible or not self.enable then
        return
    end
    self.onclick(self.target, self)
end

ISScrollingListBox = ISPanel:derive("ISScrollingListBox")

function ISScrollingListBox:new(x, y, width, height)
    local list = ISPanel:new(x, y, width, height)
    setmetatable(list, self)
    self.__index = self
    list.backgroundColor = { r = 0, g = 0, b = 0, a = 0.8 }
    list.items = {}
    list.selected = 1
    list.count = 0
    list.itemheight = FONT_HEIGHT + 14
    list.yScroll = 0
    return list
end

function ISScrollingListBox:addItem(name, item)
    local row = { text = name, item = item, itemindex = self.count + 1, height = self.itemheight }
    table.insert(self.items, row)
    self.count = self.count + 1
    return row
end

function ISScrollingListBox:clear()
    self.items = {}
    self.selected = 1
    self.count = 0
end

function ISScrollingListBox:removeItemByIndex(index)
    self.count = self.count - 1
    return table.remove(self.items, index)
end

-- The game scrolls there within some frames, and only as far as it must.
function ISScrollingListBox:ensureVisible(index)
    if index < 1 or index > #self.items then
        return
    end
    local top = (index - 1) * self.itemheight
    if top <= -self.yScroll then
        self.yScroll = -top
    elseif top + self.itemheight > -self.yScroll + self.height then
        self.yScroll = self.height - top - self.itemheight
    end
end

function ISScrollingListBox:setOnMouseDoubleClick(target, onMouseDoubleClick)
    self.onmousedblclick = onMouseDoubleClick
    self.target = target
end

function ISScrollingListBox:doDrawItem(y, item)
    return y + item.height
end

function ISScrollingListBox:prerender()
    local color = self.backgroundColor
    self:drawRect(0, 0, self.width, self.height, color.a, color.r, color.g, color.b)

    local y = self.yScroll
    for index, item in ipairs(self.items) do
        item.index = index
        y = self:doDrawItem(y, item, false)
    end
end

ISComboBox = ISPanel:derive("ISComboBox")

function ISComboBox:new(x, y, width, height, target, onChange)
    local comboBox = ISPanel:new(x, y, width, height)
    setmetatable(comboBox, self)
    self.__index = self
    comboBox.target = target
    comboBox.onChange = onChange
    comboBox.options = {}
    comboBox.selected = 0
    return comboBox
end

function ISComboBox:addOptionWithData(option, data)
    table.insert(self.options, { text = option, data = data })
    if self.selected == 0 then
        self.selected = 1
    end
end

function ISComboBox:getOptionCount()
    return #self.options
end

function ISComboBox:getOptionData(index)
    return self.options[index] and self.options[index].data or nil
end

function ISComboBox:clear()
    self.options = {}
end

function ISComboBox:pick(index)
    self.selected = index
    self.onChange(self.target, self)
end

ISModalRichText = ISPanel:derive("ISModalRichText")

function ISModalRichText:new(x, y, width, height, text, isYesNo, target, onClick)
    local dialog = ISPanel:new(x, y, width, height)
    setmetatable(dialog, self)
    self.__index = self
    dialog.text = text
    dialog.yesno = isYesNo
    dialog.target = target
    dialog.onclick = onClick
    return dialog
end

-- The game ends the pause here, even while its pause menu is open.
function ISModalRichText:destroy()
    self:setVisible(false)
    self:removeFromUIManager()
    setGameSpeed(1)
end

-- The game closes the dialog before it says which button it was.
function ISModalRichText:answer(buttonName)
    self:destroy()
    self.onclick(self.target, { internal = buttonName })
end

ISModalDialog = ISModalRichText:derive("ISModalDialog")

-- ModScriptHost makes this table and says whether it is the main menu or the pause menu.
local mainScreen = MainScreen.instance
local cornerButton = ISButton:new(SCREEN_WIDTH - 200, SCREEN_HEIGHT - 60, 160, 22, "Report bug", mainScreen, function() end)

mainScreen.children = {}
mainScreen.visible = true
mainScreen.javaObject = {}
mainScreen.addChild = ISUIElement.addChild
mainScreen.removeChild = ISUIElement.removeChild
mainScreen.drawFrame = ISUIElement.drawFrame
mainScreen.prerender = ISUIElement.prerender
mainScreen.render = ISUIElement.render
mainScreen.reportBug = cornerButton
mainScreen.termsOfService = ISButton:new(cornerButton.x, cornerButton.y - 32, 160, 22, "Terms of service", mainScreen, function() end)
mainScreen.modListDetail = ISButton:new(cornerButton.x, cornerButton.y - 32, 160, 22, "Mods", mainScreen, function() end)
mainScreen.bottomPanel.setVisible = function() end
mainScreen.bottomPanel.setHeight = ISUIElement.setHeight
mainScreen.bottomPanel.getHeight = ISUIElement.getHeight
mainScreen.bottomPanel.getChildren = ISUIElement.getChildren
mainScreen.soloScreen = ISPanel:new(0, 0, SCREEN_WIDTH, SCREEN_HEIGHT)
mainScreen.soloScreen:setVisible(false)

LoadGameScreen = ISPanel:derive("LoadGameScreen")

local loadScreen = LoadGameScreen:new(0, 0, SCREEN_WIDTH, SCREEN_HEIGHT)
loadScreen.listbox = ISScrollingListBox:new(10, 10, 600, 600)
loadScreen.playButton = ISButton:new(1700, 1000, 80, 22, "Play", loadScreen, function() end)
loadScreen.deleteButton = ISButton:new(1500, 1000, 80, 22, "Delete", loadScreen, function(self)
    self.modal = ISModalDialog:new(830, 480, 260, 120, "Delete this save?", true, self, LoadGameScreen.onDeleteModalClick)
    self.modal:addToUIManager()
end)
loadScreen:instantiate()
loadScreen:setVisible(false)
LoadGameScreen.instance = loadScreen
mainScreen.loadScreen = loadScreen

function LoadGameScreen:setSaveGamesList()
    self.listbox:clear()
    for _, folder in ipairs(getFullSaveDirectoryTable()) do
        local saveInfo = getSaveInfo(folder)
        self.listbox:addItem(folder, { gameMode = saveInfo.gameMode, saveName = saveInfo.saveName })
    end
end

-- The game decides this anew in every frame.
function LoadGameScreen:render()
    self.playButton:setVisible(self.listbox.items[self.listbox.selected] ~= nil)
end

function LoadGameScreen:onDeleteModalClick(button)
    if button.internal ~= "YES" then
        return
    end
    local listbox = LoadGameScreen.instance.listbox
    local pickedItem = listbox:removeItemByIndex(listbox.selected)
    deleteSave(pickedItem.text)
    listbox.selected = 1
    if #listbox.items == 0 then
        LoadGameScreen.instance:setVisible(false)
        mainScreen.loadOption:setVisible(false)
        mainScreen.latestSaveOption:setVisible(false)
        mainScreen.soloScreen:setVisible(true)
    end
end

local MENU = { OPTION_WIDTH = 200, OPTION_HEIGHT = 40, GROUP_SPACING = 16 }

local function addMenuOption(y)
    local option = ISUIElement:new(0, y, MENU.OPTION_WIDTH, MENU.OPTION_HEIGHT)
    table.insert(mainScreen.bottomPanel.children, option)
    return option
end

-- The game builds its menu once, and without a save it hides Load and starts the next group in its place.
local function buildMainMenu()
    local hasSaveFiles = #getFullSaveDirectoryTable() > 0
    local nextGroupY = hasSaveFiles and MENU.OPTION_HEIGHT + MENU.GROUP_SPACING or 0
    mainScreen.hasSaveFiles = hasSaveFiles
    mainScreen.bottomPanel.children = {}
    mainScreen.latestSaveOption = addMenuOption(0)
    mainScreen.latestSaveOption:setVisible(false)
    mainScreen.loadOption = addMenuOption(0)
    mainScreen.loadOption:setVisible(hasSaveFiles)
    mainScreen.tutorialOption = addMenuOption(nextGroupY)
    mainScreen.survivalOption = addMenuOption(nextGroupY + MENU.OPTION_HEIGHT)
    mainScreen.bottomPanel:setHeight(nextGroupY + MENU.OPTION_HEIGHT * 2)
end

Events.OnMainMenuEnter.Add(buildMainMenu)

ISPostDeathUI = ISPanel:derive("ISPostDeathUI")
ISPostDeathUI.instance = {}

function ISPostDeathUI.OnPlayerDeath(player)
    local panel = ISPanel:new(860, 900, 200, 86)
    setmetatable(panel, ISPostDeathUI)
    ISPostDeathUI.__index = ISPostDeathUI
    panel.buttonExit = ISButton:new(0, 32, 200, 22, "Quit to main menu", panel, function() end)
    -- The game shows its buttons only a few seconds after the death.
    panel.buttonExit:setVisible(false)
    panel:addToUIManager()
    ISPostDeathUI.instance[player:getPlayerNum()] = panel
end

Events.OnPlayerDeath.Add(ISPostDeathUI.OnPlayerDeath)

local textManager = getTextManager()

getTextManager = function()
    textManager.getFontHeight = function(_, font) return FONT_HEIGHT_MAP[font] or FONT_HEIGHT end
    textManager.MeasureStringX = function(_, font, text) return measureText(font, text) end
    return textManager
end

function isSystemWindows()
    return TestUi.isWindows
end

function getFileSeparator()
    return "\\"
end

function getModInfoByID(modId)
    return modId == "BetterSaves" and { getWorkshopID = function() return TestUi.workshopId end } or nil
end

-- The game opens no other site and says nothing about it.
local OPENED_SITES = { "https://steamcommunity.com", "https://projectzomboid.com", "https://theindiestone.com", "https://pzwiki.net" }

local function openPage(openedPages, url)
    for _, site in ipairs(OPENED_SITES) do
        if url == site or string.sub(url, 1, #site + 1) == site .. "/" then
            openedPages[#openedPages + 1] = url
        end
    end
end

function openUrl(url)
    openPage(TestUi.openedPages, url)
end

function isSteamOverlayEnabled()
    return TestUi.isSteamOverlayEnabled
end

function activateSteamOverlayToWebPage(url)
    openPage(TestUi.overlayPages, url)
end

Clipboard = {
    setClipboard = function(text) TestUi.clipboardText = text end,
}

function useTextureFiltering(isOn)
    TestUi.isTextureFilteringOn = isOn
end

local loadTexture = getTexture

getTexture = function(path)
    local texture = loadTexture(path)
    if texture then
        texture.isSmoothed = TestUi.isTextureFilteringOn
    end
    return texture
end

JoypadState = {
    getMainMenuJoypad = function() return TestUi.mainMenuJoypad end,
}

local deleteSaveOnDisk = deleteSave

function deleteSave(folder)
    for index, save in ipairs(TestUi.saves) do
        if save.folder == folder then
            table.remove(TestUi.saves, index)
            break
        end
    end
    deleteSaveOnDisk(folder)
end

-- A test fills TestUi.saves with { folder, gameMode, hasModList, isModActive }.
function getFullSaveDirectoryTable()
    local folders = {}
    for _, save in ipairs(TestUi.saves) do
        folders[#folders + 1] = save.folder
    end
    return folders
end

local function createModList(save)
    return {
        isModActive = function() return save.isModActive end,
    }
end

function getSaveInfo(folder)
    for _, save in ipairs(TestUi.saves) do
        if save.folder == folder then
            local saveName = string.match(folder, "[^\\/]+$")
            return { saveName = saveName, gameMode = save.gameMode, activeMods = save.hasModList and createModList(save) or nil }
        end
    end
    return {}
end

-- The game writes a save's list of mods from the one it keeps as currentGame.
local currentGameMods = { activeModMap = {} }

function currentGameMods:copyFrom()
    self.activeModMap = {}
end

function currentGameMods:setModActive(modId, isActive)
    self.activeModMap[modId] = isActive
end

ActiveMods = {
    getById = function(listName)
        return listName == "currentGame" and currentGameMods or { copyFrom = function() end }
    end,
}

function manipulateSavefile(folder, action)
    local modIds = {}
    for modId, isActive in pairs(currentGameMods.activeModMap) do
        if isActive then
            modIds[#modIds + 1] = modId
        end
    end
    TestUi.savefileWrites[#TestUi.savefileWrites + 1] = folder .. "|" .. action .. "|" .. table.concat(modIds, ",")
end

function TestUi.drawFrame()
    TestUi.drawnTexts = {}
    TestUi.drawnRects = {}
    TestUi.drawnPictures = {}
    TestUi.drawings = {}
    mainScreen:drawFrame()
    loadScreen:drawFrame()

    -- Drawn from a copy, since an element may close itself or open another while it is drawn.
    local elements = {}
    for index, element in ipairs(TestUi.openElements) do
        elements[index] = element
    end
    for _, element in ipairs(elements) do
        element:drawFrame()
    end
    return table.concat(TestUi.drawnTexts, "\n")
end

function TestUi.describeDrawnRects()
    local lines = {}
    for index, rect in ipairs(TestUi.drawnRects) do
        lines[index] = rect.x .. "," .. rect.y .. "," .. rect.width .. "," .. rect.height
    end
    return table.concat(lines, "\n")
end

function TestUi.findOpen(typeName)
    for index = #TestUi.openElements, 1, -1 do
        if TestUi.openElements[index].Type == typeName then
            return TestUi.openElements[index]
        end
    end
    return nil
end

function TestUi.findOpenButton(title)
    for _, element in ipairs(TestUi.openElements) do
        if element.Type == "ISButton" and element.title == title then
            return element
        end
    end
    return nil
end

function TestUi.showDeathScreenButtons()
    for _, panel in pairs(ISPostDeathUI.instance) do
        panel.buttonExit:setVisible(true)
    end
end

function TestUi.hideDeathScreen()
    for _, panel in pairs(ISPostDeathUI.instance) do
        panel:setVisible(false)
    end
end

function TestUi.openLoadScreen()
    loadScreen:setSaveGamesList()
    loadScreen:setVisible(true)
end

function TestUi.pickSaveOnLoadScreen(folder)
    for index, item in ipairs(loadScreen.listbox.items) do
        if item.text == folder then
            loadScreen.listbox.selected = index
        end
    end
end
