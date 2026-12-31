-- A helper that does not update itself stays old until the player fetches the newer one, so the mod tells them that it is out.

require "BetterSaves/BetterSavesClient"

if not BetterSaves then
    return
end

local FILE_NAME = "BetterSaves/update.txt"
local TITLE = "Better Saves helper v%s is available"

-- By then a helper that updates itself has begun.
local FIRST_LOOK_WAIT_MS = 10000

-- The game loads its scripts anew for every save, so the time of the last sign is kept in the file.
local SIGN_PAUSE_MS = 43200000

-- The words in ModProtocol.cs for an update that the helper is at.
local IS_UNDER_WAY = { fetching = true, waiting = true, installing = true }

local seenVersion = nil
local seenSinceMs = 0
local hiddenVersion = ""
local signVersion = ""
local signUnixMs = 0

BetterSavesUpdate = { TITLE_COLOR = { r = 0.6, g = 0.8, b = 1.0, a = 1 } }

local function readFile()
    local valueMap = BetterSaves.readValues(FILE_NAME) or {}
    hiddenVersion = valueMap.hiddenVersion or ""
    signVersion = valueMap.signVersion or ""
    signUnixMs = BetterSaves.readNumber(valueMap, "signUnixMs") or 0
end

local function writeFile()
    BetterSaves.writeValues(FILE_NAME, {
        "hiddenVersion=" .. hiddenVersion,
        "signVersion=" .. signVersion,
        "signUnixMs=" .. BetterSaves.toWholeNumberText(signUnixMs),
    })
end

-- Returns the version of a newer helper that does not come by itself, or nil, also when the player has hidden it.
function BetterSavesUpdate.getVersion()
    local nowMs = getTimestampMs()
    local version = BetterSaves.getReadyHelperVersion()
    if IS_UNDER_WAY[BetterSaves.getHelperUpdate()] then
        version = nil
    end
    if version ~= seenVersion or nowMs < seenSinceMs then
        seenVersion = version
        seenSinceMs = nowMs
    end
    local waitMs = BetterSaves.isHelperUpdatedByHand() and 0 or FIRST_LOOK_WAIT_MS
    if version == nil or version == hiddenVersion or nowMs - seenSinceMs < waitMs then
        return nil
    end
    return version
end

function BetterSavesUpdate.describe(version)
    return string.format(TITLE, version)
end

-- Holds until the next version is out.
function BetterSavesUpdate.hide()
    hiddenVersion = BetterSavesUpdate.getVersion() or hiddenVersion
    writeFile()
end

-- Returns whether the sign may come, and then counts it as shown.
function BetterSavesUpdate.claimSign(version, nowMs)
    local sinceSignMs = nowMs - signUnixMs
    if version == signVersion and sinceSignMs >= 0 and sinceSignMs < SIGN_PAUSE_MS then
        return false
    end
    signVersion = version
    signUnixMs = nowMs
    writeFile()
    return true
end

BetterSaves.runGuarded("reading what was told about a newer helper", readFile)
