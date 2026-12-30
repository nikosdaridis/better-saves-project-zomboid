-- Stands in for the game's PZAPI/ModOptions.lua, as far as the mod uses it.

PZAPI = PZAPI or {}
PZAPI.ModOptions = { Data = {}, Dict = {}, OtherOptions = {} }

local SAVED_OPTIONS_FILE_NAME = "ModOptions.ini"
local FIELD_SEPARATOR = "|"
local TRUE_TEXT = "true"
local FALSE_TEXT = "false"

local Options = {}
Options.__index = Options

local function register(options, option)
    option.isEnabled = true
    option.getValue = function(self) return self.value end
    option.onChangeApply = options.onChangeApply
    option.onChange = options.onChange
    table.insert(options.data, option)
    options.dict[option.id] = option
    return option
end

-- A mod replaces this on its own section, and the game calls it after Apply.
function Options:apply()
end

function Options:getOption(id)
    return self.dict[id]
end

function Options:addTitle(name)
    table.insert(self.data, { type = "title", name = name })
end

function Options:addDescription(text)
    table.insert(self.data, { type = "description", text = getText(text) })
end

function Options:addSeparator()
    table.insert(self.data, { type = "separator" })
end

function Options:addTickBox(id, name, value, tooltip)
    local option = register(self, { type = "tickbox", id = id, name = name, value = value, tooltip = tooltip })
    option.setValue = function(self, newValue)
        self.value = newValue
        if self.element ~= nil then
            self.element:setSelected(1, newValue)
        end
    end
    return option
end

function Options:addSlider(id, name, min, max, step, value, tooltip)
    local option = register(self, { type = "slider", id = id, name = name, min = min, max = max, step = step, value = value, tooltip = tooltip })
    option.setValue = function(self, newValue)
        self.value = newValue
        if self.element ~= nil then
            self.element:setCurrentValue(newValue, true)
        end
    end
    return option
end

function PZAPI.ModOptions:create(modOptionsID, name)
    local options = setmetatable({ data = {}, dict = {}, modOptionsID = modOptionsID, name = name or modOptionsID }, Options)
    table.insert(self.Data, options)
    self.Dict[modOptionsID] = options
    return options
end

function PZAPI.ModOptions:getOptions(modOptionsID)
    return self.Dict[modOptionsID]
end

function PZAPI.ModOptions:save()
    local writer = getFileWriter(SAVED_OPTIONS_FILE_NAME, true, false)
    for _, options in ipairs(self.Data) do
        for _, option in ipairs(options.data) do
            if option.getValue ~= nil then
                writer:write(option.type .. FIELD_SEPARATOR .. options.modOptionsID .. FIELD_SEPARATOR .. option.id .. FIELD_SEPARATOR .. tostring(option.value) .. "\r\n")
            end
        end
    end
    -- The game leaves out the line break here too.
    for _, line in ipairs(self.OtherOptions) do
        writer:write(line)
    end
    writer:close()
end

function PZAPI.ModOptions:load()
    self.OtherOptions = {}
    local reader = getFileReader(SAVED_OPTIONS_FILE_NAME, true)
    local line = reader:readLine()
    while line do
        local fields = luautils.split(line, FIELD_SEPARATOR)
        local options = self.Dict[fields[2]]
        local option = options and options.dict[fields[3]]
        if option and fields[1] == "slider" and tonumber(fields[4]) ~= nil then
            option.value = tonumber(fields[4])
        elseif option and fields[1] == "tickbox" and (fields[4] == TRUE_TEXT or fields[4] == FALSE_TEXT) then
            option.value = fields[4] == TRUE_TEXT
        elseif not option then
            table.insert(self.OtherOptions, line)
        end
        line = reader:readLine()
    end
    reader:close()
end
