-- Stands in for what the game's MainOptions.lua does with the options of mods.

TestOptionsScreen = {}

local SLIDER_TYPE = "slider"
local TICK_BOX_TYPE = "tickbox"
local ONLY_TICK_BOX_INDEX = 1

local function newSlider(option)
    local slider = {
        minValue = option.min,
        maxValue = option.max,
        stepValue = option.step,
        currentValue = option.min,
        label = { name = "" },
    }

    function slider.label:setName(name)
        self.name = name
    end

    function slider:setValues(minValue, maxValue, stepValue, shiftValue, isCurrentValueKept)
        self.minValue = minValue
        self.maxValue = maxValue
        self.stepValue = stepValue
        self.shiftValue = shiftValue
        if not isCurrentValueKept then
            self:setCurrentValue(self.currentValue)
        end
    end

    function slider:setCurrentValue(value, isChangeSilent)
        local stepsPerUnit = 1 / self.stepValue
        value = math.floor(value * stepsPerUnit + 0.5) / stepsPerUnit
        if value < self.minValue then
            value = self.minValue
        end
        if value > self.maxValue then
            value = self.maxValue
        end
        self.currentValue = value
        -- The game redraws the number beside the slider only for a change the player made.
        if not isChangeSilent then
            self.label:setName(tostring(value))
        end
    end

    function slider:getCurrentValue()
        return self.currentValue
    end

    return slider
end

local function newTickBox()
    local tickBox = { selectedMap = {} }

    function tickBox:setSelected(index, isSelected)
        self.selectedMap[index] = isSelected
    end

    function tickBox:isSelected(index)
        return self.selectedMap[index] == true
    end

    return tickBox
end

local function forEachControl(visit)
    for _, options in ipairs(PZAPI.ModOptions.Data) do
        for _, option in ipairs(options.data) do
            if option.element ~= nil then
                visit(option)
            end
        end
    end
end

local function readControl(option)
    if option.type == SLIDER_TYPE then
        return option.element:getCurrentValue()
    end
    return option.element:isSelected(ONLY_TICK_BOX_INDEX)
end

local function findOption(sectionId, optionId)
    return PZAPI.ModOptions.Dict[sectionId].dict[optionId]
end

function TestOptionsScreen.show()
    forEachControl(function(option)
        if option.type == SLIDER_TYPE then
            option.element.label:setName(tostring(option.value))
            option.element:setCurrentValue(option.value, true)
        else
            option.element:setSelected(ONLY_TICK_BOX_INDEX, option.value)
        end
    end)
end

function TestOptionsScreen.build()
    PZAPI.ModOptions:load()

    for _, options in ipairs(PZAPI.ModOptions.Data) do
        for _, option in ipairs(options.data) do
            if option.type == SLIDER_TYPE then
                option.element = newSlider(option)
            elseif option.type == TICK_BOX_TYPE then
                option.element = newTickBox()
            end
        end
    end

    TestOptionsScreen.show()
end

function TestOptionsScreen.move(sectionId, optionId, value)
    local option = findOption(sectionId, optionId)
    if option.type == SLIDER_TYPE then
        option.element:setCurrentValue(value, false)
    else
        option.element:setSelected(ONLY_TICK_BOX_INDEX, value)
    end
end

function TestOptionsScreen.apply()
    forEachControl(function(option)
        local controlValue = readControl(option)
        if option.onChangeApply and option.value ~= controlValue then
            option:onChangeApply(controlValue)
        end
        option.value = controlValue
    end)

    for _, options in ipairs(PZAPI.ModOptions.Data) do
        options:apply()
    end

    PZAPI.ModOptions:save()
    TestOptionsScreen.show()
end

function TestOptionsScreen.read(sectionId, optionId)
    local option = findOption(sectionId, optionId)
    local control = option.element
    return option.value, control and readControl(option), control and control.label and control.label.name, control and control.maxValue,
        control and control.minValue
end

function TestOptionsScreen.hasSection(sectionId)
    return PZAPI.ModOptions.Dict[sectionId] ~= nil
end

function TestOptionsScreen.breakOptions(sectionId)
    for _, option in ipairs(PZAPI.ModOptions.Dict[sectionId].data) do
        if option.getValue ~= nil then
            option.getValue = function()
                error("this version of the game reads an option another way")
            end
        end
    end
end
