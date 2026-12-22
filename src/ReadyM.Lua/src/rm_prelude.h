#pragma once

// Run once per state, after readym is built: (readym, schema, entity_of, entity_id). What a call's kinds alone do not
// carry is done here, in Lua, around the plain functions the runtime made: a struct to and from its bytes by the
// layout the schema gives, an entity kept as the shape the call names, a record of options taken as one table, a
// handler's arguments read as what they are. And a mod's export is moved under readym.exports, by its dotted name.
static const char* const RmPrelude = R"lua(
local readym, schema, entity_of, entity_id = ...
local structs = schema.__shapes and schema.__shapes.structs or {}
local pack, unpack, rep, char, byte = string.pack, string.unpack, string.rep, string.char, string.byte

local scalar = { i8 = "i1", u8 = "I1", i16 = "<i2", u16 = "<I2", i32 = "<i4", u32 = "<I4", i64 = "<i8", u64 = "<I8", f32 = "<f", f64 = "<d" }
local inline = { str64 = 64, str256 = 256 }

local ordered = {}
local function fields_of(name)
    local known = ordered[name]
    if known then return known end
    known = {}
    for field, at in pairs(structs[name].fields) do known[#known + 1] = { name = field, offset = at[1], kind = at[2], bias = at.bias or 0 } end
    table.sort(known, function(a, b) return a.offset < b.offset end)
    ordered[name] = known
    return known
end

local encode, decode

-- A value as the bytes of its kind. A member a table leaves out is zero, empty or false
function encode(kind, bias, value, what)
    if kind == "bool" then return pack("B", value and 1 or 0) end
    local format = scalar[kind]
    if format then
        if value == nil then value = 0 end
        if type(value) ~= "number" then error(what .. " is a number, got " .. type(value), 0) end
        return pack(format, value + bias)
    end
    local size = inline[kind]
    if size then
        if value == nil then value = "" end
        if type(value) ~= "string" then error(what .. " is a string, got " .. type(value), 0) end
        if #value > size - 2 then error(what .. " holds " .. (size - 2) .. " bytes of text, got " .. #value, 0) end
        return char(#value, 0) .. value .. rep("\0", size - 2 - #value)
    end
    if kind == "guid" then
        local hex = type(value) == "string" and value:gsub("-", "") or ""
        if #hex ~= 32 or hex:find("%X") then error(what .. " is a guid as text, such as 01234567-89ab-cdef-0123-456789abcdef", 0) end
        local b = {}
        for i = 1, 32, 2 do b[#b + 1] = tonumber(hex:sub(i, i + 1), 16) end
        return char(b[4], b[3], b[2], b[1], b[6], b[5], b[8], b[7], table.unpack(b, 9, 16))
    end
    local described = structs[kind]
    if not described then
        if type(value) == "string" then return value end
        error(what .. ": " .. kind .. " is a struct this mod is not shown", 0)
    end
    if value == nil then value = {} end
    if type(value) ~= "table" and type(value) ~= "userdata" then error(what .. " is a " .. kind .. ", got " .. type(value), 0) end
    local parts, at = {}, 0
    for _, field in ipairs(fields_of(kind)) do
        if field.offset > at then parts[#parts + 1] = rep("\0", field.offset - at) end
        local piece = encode(field.kind, field.bias, value[field.name], what .. "." .. field.name)
        parts[#parts + 1] = piece
        at = field.offset + #piece
    end
    if described.size > at then parts[#parts + 1] = rep("\0", described.size - at) end
    return table.concat(parts)
end

-- The value those bytes are, from a place in them. A struct is a table of its own: the mod's copy
function decode(kind, bias, bytes, at)
    if kind == "bool" then return byte(bytes, at) ~= 0 end
    local format = scalar[kind]
    if format then return unpack(format, bytes, at) - bias end
    if inline[kind] then
        local length, wide = byte(bytes, at), byte(bytes, at + 1)
        local text = bytes:sub(at + 2, at + 1 + length)
        if wide == 0 then return text end
        local units = {}
        for i = 1, #text - 1, 2 do units[#units + 1] = unpack("<I2", text, i) end
        return utf8.char(table.unpack(units))
    end
    if kind == "guid" then
        local b = { byte(bytes, at, at + 15) }
        return ("%02x%02x%02x%02x-%02x%02x-%02x%02x-%02x%02x-%02x%02x%02x%02x%02x%02x"):format(
            b[4], b[3], b[2], b[1], b[6], b[5], b[8], b[7], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16])
    end
    if not structs[kind] then return at == 1 and bytes or bytes:sub(at) end
    local value = {}
    for _, field in ipairs(fields_of(kind)) do value[field.name] = decode(field.kind, field.bias, bytes, at + field.offset) end
    return value
end

local into, outof

-- What turns a mod's value into what crosses, for one kind of the schema; nil when it crosses as it is
function into(spec)
    local what, bias = spec:match("^bytes:(.-):(%-?%d+)$")
    what = what or spec:match("^bytes:(.+)$")
    if what then
        bias = tonumber(bias) or 0
        return function(value, name) return encode(what, bias, value, name) end
    end
    if spec:sub(1, 6) == "entity" then return function(value) return entity_id(value) end end
    local arguments = spec:match("^fn%((.*)%)$")
    if arguments then
        local readers, count = {}, 0
        for one in arguments:gmatch("[^,]+") do
            count = count + 1
            readers[count] = outof(one)
        end
        if next(readers) == nil then return nil end
        return function(handler, name)
            if type(handler) ~= "function" then error(name .. " is a function, got " .. type(handler), 0) end
            return function(...)
                local given = table.pack(...)
                for i = 1, count do
                    if readers[i] then given[i] = readers[i](given[i]) end
                end
                return handler(table.unpack(given, 1, count))
            end
        end
    end
    return nil
end

-- The same the other way: what crossed, as the mod reads it
function outof(spec)
    local what, bias = spec:match("^bytes:(.-):(%-?%d+)$")
    what = what or spec:match("^bytes:(.+)$")
    if what then
        bias = tonumber(bias) or 0
        return function(bytes) return decode(what, bias, bytes, 1) end
    end
    if spec:sub(1, 7) == "entity:" then
        local shape = spec:sub(8)
        return function(id) return entity_of(shape, id) end
    end
    return nil
end

local exports = {}
for module, functions in pairs(schema) do
    local made = readym[module]
    if type(made) == "table" and module:sub(1, 2) ~= "__" then
        for name, described in pairs(functions) do
            if type(described) == "table" then
                local raw, label = made[name], module .. "." .. name
                local count, record = #described.params, described.record
                local writers, typed = {}, record ~= nil
                for i, spec in ipairs(described.params) do
                    writers[i] = into(spec)
                    typed = typed or writers[i] ~= nil
                end
                local reader = described.found and outof(described.found) or outof(described.ret)
                if typed or reader then
                    made[name] = function(...)
                        local given = table.pack(...)
                        if record then
                            -- One table of options, spread into the arguments it stands for. What it leaves out is
                            -- not sent, and keeps what the record gives it
                            local options = given[record.at]
                            if options ~= nil and type(options) ~= "table" then error(label .. " takes a table of options, got " .. type(options), 0) end
                            local spread = {}
                            for i = 1, record.at - 1 do spread[i] = given[i] end
                            for i, member in ipairs(record.names) do spread[record.at + i - 1] = options and options[member] end
                            for i = record.at + 1, given.n do spread[i + #record.names - 1] = given[i] end
                            given = spread
                        end
                        for i = 1, count do
                            if writers[i] and given[i] ~= nil then given[i] = writers[i](given[i], label .. ", argument " .. i) end
                        end
                        -- An error is the caller's: it names the mod's line, not this one
                        local ok, result = pcall(raw, table.unpack(given, 1, count))
                        if not ok then error(result, 2) end
                        if reader and result ~= nil then return reader(result) end
                        return result
                    end
                end
            end
        end
        -- A mod's export is reached by its dotted name, as a shape is; the host's own stay short
        if type(functions.__path) == "string" then
            exports[functions.__path] = made
            readym[module] = nil
        end
    end
end

local function strict(label)
    return setmetatable({}, {
        __index = function(_, key) error(label .. " has no '" .. tostring(key) .. "'", 2) end,
        __metatable = false,
    })
end

local tree = strict("readym.exports")
for path, made in pairs(exports) do
    local at, label = tree, "readym.exports"
    local parts = {}
    for part in path:gmatch("[^.]+") do parts[#parts + 1] = part end
    for i = 1, #parts - 1 do
        label = label .. "." .. parts[i]
        local inner = rawget(at, parts[i])
        if inner == nil then
            inner = strict(label)
            rawset(at, parts[i], inner)
        end
        at = inner
    end
    rawset(at, parts[#parts], made)
end
readym.exports = tree
)lua";
