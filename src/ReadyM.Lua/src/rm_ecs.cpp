// readym.shapes and readym.entities: the ECS read from Lua, over the host's internal exports. One accessor serves every
// shape: a field is a column, an offset and a kind from the schema's __shapes, read straight from the host's memory.
#include <climits>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <deque>
#include <string>
#include <vector>

#include "rm_ecs.h"
#include "lauxlib.h"

namespace
{
    enum Kind : uint8_t { K_BOOL, K_I8, K_U8, K_I16, K_U16, K_I32, K_U32, K_I64, K_U64, K_F32, K_F64, K_STR256, K_STRING, K_STRUCT, K_STR64 };

    struct RmStruct;

    // A field of a shape (column set) or of a nested struct (column unused): where its value is and what it is
    struct RmField
    {
        uint16_t column;
        uint32_t offset;
        uint8_t kind;
        const RmStruct* nested;   // K_STRUCT only
        bool indexed;             // found by its value: written through the host, which holds the index
        bool read_only;           // held in a component of the SDK before: a write would skip what makes it replicate
        const rm_write_recipe* recipe;   // how the host says such a field is written, when it can be; the host's memory
        uint16_t times_column;    // the column of its component's times, from 1; 0 when the times are no column
        int32_t bias;             // what the stored number is kept shifted by: the value is the stored number less it
    };

    // A struct of several fields, as a component nests one. fields_ref: Lua table, field name -> RmField* (light)
    struct RmStruct
    {
        struct ::RmEcs* ecs = nullptr;   // whose strings a string member's identifier is looked up in
        std::string name;
        uint32_t size = 0;
        int fields_ref = LUA_NOREF;
        std::deque<RmField> fields;
    };

    struct RmShape
    {
        int shape_id = -1;                // what a create takes; -1 for a shape mods cannot create entities of
        std::vector<int32_t> components;
        int fields_ref = LUA_NOREF;
        std::deque<RmField> fields;
    };

    struct RmChunk
    {
        std::vector<uint64_t> entities;       // copied: the host's are valid only during its callback
        std::vector<const uint8_t*> columns;  // addresses in the host's memory, valid while the world keeps its shape
        std::vector<int32_t> strides;
    };

    // The host's ChunkComponent
    struct HostColumn
    {
        const uint8_t* data;
        void* heap_self;
        int32_t stride;
    };

    struct Selected
    {
        uint16_t column;
        uint32_t offset;
        uint8_t kind;
        const RmStruct* nested;
        int32_t bias;
    };
}

// Everything the ECS binding keeps for one mod part
struct RmEcs
{
    LuaModInstance* instance = nullptr;
    RmFnDesc query{}, locate{}, is_alive{};
    // The host's entity rules and strings; fn 0 when the host exports none
    RmFnDesc create{}, del{}, begin_query{}, end_query{}, intern{}, text_of{};
    // Indexes, handlers, and the game's own structure
    RmFnDesc write_indexed{}, find{}, on_created{}, on_deleted{}, off_entity{}, write{};
    RmFnDesc query_in_scope{}, query_in_dimension{}, scope_of{}, make_resident{}, end_residency{}, is_resident{};
    int strings_ref = LUA_NOREF;      // Lua table: string id -> its Lua string, so a repeated read allocates nothing
    bool available = false;
    std::deque<RmStruct> structs;
    std::vector<struct RmQuery*> open;
};

// The query, its own cursor, and what select yields. A userdata; its user value is the table of its sub-views.
struct RmQuery
{
    RmEcs* ecs;
    const RmShape* shape;
    std::vector<RmChunk> chunks;
    size_t chunk = 0;
    int row = -1;
    bool open = false;
    std::vector<Selected> selected;
    std::string collect_error;
    // Narrowed to what one scope holds, or to one dimension: the host then hands out entities, not columns
    uint64_t scope = 0;
    int64_t dimension = -1;
    // The last few fields read through the cursor, by the address of the name's string: a loop reads the same ones
    // every row. Only a short name is remembered: Lua keeps one copy of each, which the shape's field table holds
    static constexpr int Remembered = 4;
    const void* read_name[Remembered] = {};
    const RmField* read_field[Remembered] = {};
    int read_next = 0;
    std::vector<uint64_t> found;
};

namespace
{
    const char* const ShapeMeta = "readym.shape";
    const char* const QueryMeta = "readym.query";
    const char* const SubViewMeta = "readym.struct_view";
    const char* const ValueMeta = "readym.struct";
    const char* const EntityMeta = "readym.entity";
    const char* const FieldMeta = "readym.field";

    // A field as a value: Flag.label, or Flag.position.z for a member of a struct field. What a lookup and a select take
    struct RmFieldRef
    {
        const RmShape* shape;
        uint16_t column;
        uint32_t offset;
        uint8_t kind;
        const RmStruct* nested;
        bool indexed;
        int32_t bias;
    };

    // A struct field of the current row: follows its query's cursor. User value: the query, kept alive
    struct RmSubView
    {
        RmQuery* query;
        uint16_t column;
        uint32_t offset;
        const RmStruct* type;
    };

    // A struct's bytes of its own: id:copy(), and a struct that select yields. The bytes follow the header
    struct RmStructValue
    {
        const RmStruct* type;
        bool frozen;   // read off an entity or yielded by select: writing it would change nothing but the copy
    };

    // An entity kept past its loop. Its reads ask the host where the component is, each time
    struct RmEntity
    {
        RmEcs* ecs;
        const RmShape* shape;
        uint64_t entity;
    };

    RmEcs* ecs_of(lua_State* L) { return static_cast<RmEcs*>(lua_touserdata(L, lua_upvalueindex(1))); }

    uint8_t kind_from(lua_State* L, const char* text)
    {
        static const struct { const char* name; uint8_t kind; } kinds[] = {
            { "bool", K_BOOL }, { "i8", K_I8 }, { "u8", K_U8 }, { "i16", K_I16 }, { "u16", K_U16 }, { "i32", K_I32 }, { "u32", K_U32 },
            { "i64", K_I64 }, { "u64", K_U64 }, { "f32", K_F32 }, { "f64", K_F64 }, { "str256", K_STR256 }, { "string", K_STRING },
            { "str64", K_STR64 },   // laid out as the longer: its length, its width, its bytes
        };
        for (const auto& k : kinds)
            if (std::strcmp(text, k.name) == 0)
                return k.kind;
        (void)L;
        return K_STRUCT;
    }

    // An inline string: its length in bytes, whether it is UTF-16, then the bytes
    void push_str256(lua_State* L, const uint8_t* p)
    {
        uint8_t length = p[0];
        const uint8_t* bytes = p + 2;
        if (p[1] == 0)
        {
            lua_pushlstring(L, reinterpret_cast<const char*>(bytes), length);
            return;
        }

        luaL_Buffer buffer;
        luaL_buffinit(L, &buffer);
        for (int i = 0; i + 1 < length; i += 2)
        {
            uint32_t code = static_cast<uint32_t>(bytes[i] | (bytes[i + 1] << 8));
            if (code >= 0xD800 && code <= 0xDBFF && i + 3 < length)
            {
                uint32_t low = static_cast<uint32_t>(bytes[i + 2] | (bytes[i + 3] << 8));
                if (low >= 0xDC00 && low <= 0xDFFF)
                {
                    code = 0x10000 + ((code - 0xD800) << 10) + (low - 0xDC00);
                    i += 2;
                }
            }

            char utf8[4];
            int n = 0;
            if (code < 0x80) utf8[n++] = static_cast<char>(code);
            else if (code < 0x800) { utf8[n++] = static_cast<char>(0xC0 | (code >> 6)); utf8[n++] = static_cast<char>(0x80 | (code & 0x3F)); }
            else if (code < 0x10000) { utf8[n++] = static_cast<char>(0xE0 | (code >> 12)); utf8[n++] = static_cast<char>(0x80 | ((code >> 6) & 0x3F)); utf8[n++] = static_cast<char>(0x80 | (code & 0x3F)); }
            else { utf8[n++] = static_cast<char>(0xF0 | (code >> 18)); utf8[n++] = static_cast<char>(0x80 | ((code >> 12) & 0x3F)); utf8[n++] = static_cast<char>(0x80 | ((code >> 6) & 0x3F)); utf8[n++] = static_cast<char>(0x80 | (code & 0x3F)); }
            luaL_addlstring(&buffer, utf8, static_cast<size_t>(n));
        }
        luaL_pushresult(&buffer);
    }

    template <typename T> T read(const uint8_t* p)
    {
        T value;
        std::memcpy(&value, p, sizeof(T));
        return value;
    }

    // Any kind but a struct
    void push_scalar(lua_State* L, uint8_t kind, const uint8_t* p)
    {
        switch (kind)
        {
            case K_BOOL: lua_pushboolean(L, *p != 0); break;
            case K_I8: lua_pushinteger(L, read<int8_t>(p)); break;
            case K_U8: lua_pushinteger(L, read<uint8_t>(p)); break;
            case K_I16: lua_pushinteger(L, read<int16_t>(p)); break;
            case K_U16: lua_pushinteger(L, read<uint16_t>(p)); break;
            case K_I32: lua_pushinteger(L, read<int32_t>(p)); break;
            case K_U32: lua_pushinteger(L, read<uint32_t>(p)); break;
            case K_I64: lua_pushinteger(L, read<int64_t>(p)); break;
            case K_U64: lua_pushinteger(L, static_cast<lua_Integer>(read<uint64_t>(p))); break;
            case K_F32: lua_pushnumber(L, read<float>(p)); break;
            case K_F64: lua_pushnumber(L, read<double>(p)); break;
            case K_STR256: case K_STR64: push_str256(L, p); break;
            default: lua_pushnil(L); break;
        }
    }

    // One call to an internal host function. False when the host refused, with its reason in error->message
    bool host_call(RmEcs* ecs, const RmFnDesc& fn, rm_value* args, int argc, rm_value* ret, rm_error* error)
    {
        rm_call call = {};
        call.fn = fn.fn;
        call.caller = ecs->instance;
        call.argc = argc;
        call.retc = ret != nullptr ? 1 : 0;
        call.args = args;
        call.rets = ret;
        call.error = error;
        bool ok = fn.fn != 0 && ecs->instance->host->invoke(&call) == RM_OK;
        if (fn.fn == 0)
            std::snprintf(error->message, RM_ERROR_MESSAGE_CAPACITY, "this host does not export it");
        error->message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
        return ok;
    }

    // A string field holds an identifier; its text is the host's, fetched once per state and kept
    void push_string(lua_State* L, RmEcs* ecs, uint32_t id)
    {
        lua_rawgeti(L, LUA_REGISTRYINDEX, ecs->strings_ref);
        lua_rawgeti(L, -1, static_cast<lua_Integer>(id));
        if (lua_isnil(L, -1))
        {
            lua_pop(L, 1);
            rm_value arg = {};
            arg.kind = RM_I32;
            arg.i = static_cast<int64_t>(id);
            rm_value ret = {};
            rm_error error = {};
            if (!host_call(ecs, ecs->text_of, &arg, 1, &ret, &error))
                luaL_error(L, "a string field could not be read: %s", error.message);
            lua_pushlstring(L, static_cast<const char*>(ret.p), ret.len);
            lua_pushvalue(L, -1);
            lua_rawseti(L, -3, static_cast<lua_Integer>(id));
        }
        lua_remove(L, -2);
    }

    // A field of a shape, of any kind but a struct
    void push_field(lua_State* L, RmEcs* ecs, uint8_t kind, const uint8_t* p, int32_t bias = 0)
    {
        if (kind == K_STRING)
            push_string(L, ecs, read<uint32_t>(p));
        else
            push_scalar(L, kind, p);

        // A number kept shifted, as a dimension's id is, reads as the value it stands for
        if (bias != 0 && lua_isinteger(L, -1))
        {
            lua_Integer stored = lua_tointeger(L, -1);
            lua_pop(L, 1);
            lua_pushinteger(L, stored - bias);
        }
    }

    template <typename T> void store(uint8_t* p, T value) { std::memcpy(p, &value, sizeof(T)); }

    // The value at valueIndex into a field, strictly: the right Lua type, an integer in the field's range
    void write_field(lua_State* L, RmEcs* ecs, uint8_t kind, uint8_t* p, int valueIndex, const char* name, int32_t bias = 0)
    {
        int type = lua_type(L, valueIndex);
        switch (kind)
        {
            case K_BOOL:
                if (type != LUA_TBOOLEAN)
                    luaL_error(L, "%s is a boolean, got %s", name, luaL_typename(L, valueIndex));
                *p = lua_toboolean(L, valueIndex) ? 1 : 0;
                return;
            case K_I8: case K_U8: case K_I16: case K_U16: case K_I32: case K_U32: case K_I64: case K_U64:
            {
                // As Lua's own integer arguments: a float that is a whole number is one; a string never is
                int whole = 0;
                lua_Integer v = type == LUA_TNUMBER ? lua_tointegerx(L, valueIndex, &whole) : 0;
                if (!whole)
                    luaL_error(L, "%s is an integer, got %s", name, type == LUA_TNUMBER ? "a number with a fraction" : luaL_typename(L, valueIndex));
                v += bias;   // a number kept shifted is stored as the value and what it is shifted by
                lua_Integer low = 0, high = 0;
                switch (kind)
                {
                    case K_I8: low = INT8_MIN; high = INT8_MAX; break;
                    case K_U8: high = UINT8_MAX; break;
                    case K_I16: low = INT16_MIN; high = INT16_MAX; break;
                    case K_U16: high = UINT16_MAX; break;
                    case K_I32: low = INT32_MIN; high = INT32_MAX; break;
                    case K_U32: high = UINT32_MAX; break;
                    default: low = LUA_MININTEGER; high = LUA_MAXINTEGER; break;
                }
                if (v < low || v > high)
                    luaL_error(L, "%s cannot hold %I: out of range", name, v);
                switch (kind)
                {
                    case K_I8: case K_U8: store(p, static_cast<uint8_t>(v)); break;
                    case K_I16: case K_U16: store(p, static_cast<uint16_t>(v)); break;
                    case K_I32: case K_U32: store(p, static_cast<uint32_t>(v)); break;
                    default: store(p, static_cast<uint64_t>(v)); break;
                }
                return;
            }
            case K_F32:
            case K_F64:
                if (type != LUA_TNUMBER)
                    luaL_error(L, "%s is a number, got %s", name, luaL_typename(L, valueIndex));
                if (kind == K_F32) store(p, static_cast<float>(lua_tonumber(L, valueIndex)));
                else store(p, static_cast<double>(lua_tonumber(L, valueIndex)));
                return;
            case K_STRING:
            {
                if (type != LUA_TSTRING)
                    luaL_error(L, "%s is a string, got %s", name, luaL_typename(L, valueIndex));
                size_t length = 0;
                rm_value arg = {};
                arg.kind = RM_STR;
                arg.p = lua_tolstring(L, valueIndex, &length);
                arg.len = static_cast<uint32_t>(length);
                rm_value ret = {};
                rm_error error = {};
                if (!host_call(ecs, ecs->intern, &arg, 1, &ret, &error))
                    luaL_error(L, "%s could not be written: %s", name, error.message);
                store(p, static_cast<uint32_t>(ret.i));
                return;
            }
            case K_STR256:
            case K_STR64:
            {
                // Text lying inline: UTF-8, its length before it. Refused when it does not fit, never cut
                if (type != LUA_TSTRING)
                    luaL_error(L, "%s is a string, got %s", name, luaL_typename(L, valueIndex));
                size_t length = 0;
                const char* text = lua_tolstring(L, valueIndex, &length);
                size_t size = kind == K_STR256 ? 256 : 64;
                if (length > size - 2)
                    luaL_error(L, "%s holds %d bytes of text, got %d", name, static_cast<int>(size - 2), static_cast<int>(length));
                std::memset(p, 0, size);
                p[0] = static_cast<uint8_t>(length);
                std::memcpy(p + 2, text, length);
                return;
            }
            default:
                luaL_error(L, "%s cannot be written from Lua yet", name);
        }
    }

    // bytes null: all zero
    void push_struct_value(lua_State* L, const RmStruct* type, const uint8_t* bytes, bool frozen)
    {
        auto* value = static_cast<RmStructValue*>(lua_newuserdatauv(L, sizeof(RmStructValue) + type->size, 0));
        value->type = type;
        value->frozen = frozen;
        if (bytes != nullptr)
            std::memcpy(value + 1, bytes, type->size);
        else
            std::memset(value + 1, 0, type->size);
        luaL_setmetatable(L, ValueMeta);
    }

    // The field a key names in a fields table, or null. Leaves the stack as it was
    const RmField* find_field(lua_State* L, int fields_ref, int key)
    {
        lua_rawgeti(L, LUA_REGISTRYINDEX, fields_ref);
        lua_pushvalue(L, key);
        lua_rawget(L, -2);
        auto* field = static_cast<const RmField*>(lua_touserdata(L, -1));
        lua_pop(L, 2);
        return field;
    }

    // [-1]: a table of name -> { [column,] offset, kind }. Fills fields and builds the name table; pops nothing
    void read_fields(lua_State* L, RmEcs* ecs, bool columns, std::deque<RmField>& fields, int* fields_ref)
    {
        int source = lua_gettop(L);
        lua_newtable(L);
        int names = lua_gettop(L);
        lua_pushnil(L);
        while (lua_next(L, source) != 0)
        {
            RmField field{};
            int at = 1;
            if (columns)
            {
                lua_geti(L, -1, at++);
                field.column = static_cast<uint16_t>(lua_tointeger(L, -1) - 1);
                lua_pop(L, 1);
            }
            lua_geti(L, -1, at++);
            field.offset = static_cast<uint32_t>(lua_tointeger(L, -1));
            lua_pop(L, 1);
            lua_geti(L, -1, at);
            const char* kind = luaL_checkstring(L, -1);
            field.kind = kind_from(L, kind);
            if (field.kind == K_STRUCT)
            {
                for (const auto& known : ecs->structs)
                    if (known.name == kind)
                        field.nested = &known;
                if (field.nested == nullptr)
                    luaL_error(L, "schema: a shape names the struct %s, which is not described", kind);
            }
            lua_pop(L, 1);
            lua_geti(L, -1, at + 1);   // true for an indexed field
            field.indexed = lua_toboolean(L, -1) != 0;
            lua_pop(L, 1);
            lua_geti(L, -1, at + 2);   // true for a field SDK 2.0 mods read and cannot write
            field.read_only = lua_toboolean(L, -1) != 0;
            lua_pop(L, 1);
            lua_geti(L, -1, at + 3);   // the address of the field's write recipe
            field.recipe = reinterpret_cast<const rm_write_recipe*>(static_cast<intptr_t>(lua_tointeger(L, -1)));
            lua_pop(L, 1);
            lua_geti(L, -1, at + 4);
            field.times_column = static_cast<uint16_t>(lua_tointeger(L, -1));
            lua_pop(L, 1);
            lua_getfield(L, -1, "bias");
            field.bias = static_cast<int32_t>(lua_tointeger(L, -1));
            lua_pop(L, 1);

            fields.push_back(field);
            lua_pushvalue(L, -2);
            lua_pushlightuserdata(L, &fields.back());
            lua_rawset(L, names);
            lua_pop(L, 1);
        }
        *fields_ref = luaL_ref(L, LUA_REGISTRYINDEX);
    }

    void close_query(lua_State* L, RmQuery* query)
    {
        (void)L;
        if (query->open && query->ecs->end_query.fn != 0)
        {
            // The host applies what was deferred while this, the last open query, was walked. Never raises: this runs
            // from collection too, and a mod already destroyed has no query left for the host to close
            rm_error error = {};
            host_call(query->ecs, query->ecs->end_query, nullptr, 0, nullptr, &error);
        }
        query->open = false;
        query->chunks.clear();
        query->chunk = 0;
        query->row = -1;
        auto& open = query->ecs->open;
        for (size_t i = 0; i < open.size(); i++)
        {
            if (open[i] == query)
            {
                open.erase(open.begin() + static_cast<std::ptrdiff_t>(i));
                break;
            }
        }
    }

    // The address of a column's value in the cursor's row; raises when the query has ended
    const uint8_t* row_address(lua_State* L, const RmQuery* query, uint16_t column, uint32_t offset)
    {
        if (!query->open || query->row < 0)
            luaL_error(L, "the query this view belongs to has ended: keep() an entity or copy() a struct to use it after the loop");
        const RmChunk& chunk = query->chunks[query->chunk];
        if (chunk.columns[column] == nullptr)
            luaL_error(L, "this field's component is a mod's own, which Lua mods cannot read yet");
        return chunk.columns[column] + static_cast<size_t>(query->row) * static_cast<size_t>(chunk.strides[column]) + offset;
    }

    int64_t ask_host(lua_State* L, RmEcs* ecs, const RmFnDesc& fn, uint64_t entity, int32_t component);
    int entity_as(lua_State* L);
    int query_in_scope(lua_State* L);
    int query_in_dimension(lua_State* L);

    // A narrowed query's callback: entities*, count. Only noted here; their components are asked for once the host's
    // call has returned
    int collect_entities(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(lua_touserdata(L, lua_upvalueindex(1)));
        auto* entities = reinterpret_cast<const uint64_t*>(static_cast<intptr_t>(lua_tointeger(L, 1)));
        auto count = static_cast<int>(lua_tointeger(L, 2));
        if (count > 0 && entities != nullptr)
            query->found.insert(query->found.end(), entities, entities + count);
        return 0;
    }

    // The host calls this once per matching archetype, through the runtime's call: entities*, count, columns*
    int collect_chunk(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(lua_touserdata(L, lua_upvalueindex(1)));
        auto* entities = reinterpret_cast<const uint64_t*>(static_cast<intptr_t>(lua_tointeger(L, 1)));
        auto count = static_cast<int>(lua_tointeger(L, 2));
        auto* columns = reinterpret_cast<const HostColumn*>(static_cast<intptr_t>(lua_tointeger(L, 3)));
        if (count <= 0 || entities == nullptr || columns == nullptr)
            return 0;

        RmChunk chunk;
        chunk.entities.assign(entities, entities + count);
        for (size_t i = 0; i < query->shape->components.size(); i++)
        {
            // No address: a mod's own component, in memory that never leaves its runtime. Its entities are still
            // matched and counted; reading one of its fields raises
            chunk.columns.push_back(columns[i].data);
            chunk.strides.push_back(columns[i].stride);
        }
        query->chunks.push_back(std::move(chunk));
        return 0;
    }

    // One host call: every matching archetype's entities and column addresses
    void collect(lua_State* L, RmQuery* query)
    {
        RmEcs* ecs = query->ecs;
        query->chunks.clear();
        query->collect_error.clear();

        // From here until the query closes the host defers deletes and refuses creates: the columns must not move
        rm_error begun = {};
        if (ecs->begin_query.fn != 0 && !host_call(ecs, ecs->begin_query, nullptr, 0, nullptr, &begun))
            luaL_error(L, "entities.query: %s", begun.message);

        bool narrowed = query->scope != 0 || query->dimension >= 0;
        query->found.clear();
        lua_pushlightuserdata(L, query);
        lua_pushcclosure(L, narrowed ? collect_entities : collect_chunk, 1);
        int ref = luaL_ref(L, LUA_REGISTRYINDEX);   // the host releases it when the query returns

        // Narrowed: what it is narrowed to goes first
        rm_value args[4] = {};
        int first = narrowed ? 1 : 0;
        if (query->scope != 0)
        {
            args[0].kind = RM_I64;
            args[0].i = static_cast<int64_t>(query->scope);
        }
        else if (narrowed)
        {
            args[0].kind = RM_I32;
            args[0].i = query->dimension;
        }
        args[first].kind = RM_I64;
        args[first].i = static_cast<int64_t>(reinterpret_cast<intptr_t>(query->shape->components.data()));
        args[first + 1].kind = RM_I32;
        args[first + 1].i = static_cast<int64_t>(query->shape->components.size());
        args[first + 2].kind = RM_REF;
        args[first + 2].i = ref;

        rm_error error = {};
        rm_call call = {};
        call.fn = query->scope != 0 ? ecs->query_in_scope.fn : narrowed ? ecs->query_in_dimension.fn : ecs->query.fn;
        call.caller = ecs->instance;
        call.argc = first + 3;
        call.args = args;
        call.error = &error;
        if (ecs->instance->host->invoke(&call) != RM_OK)
        {
            error.message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
            query->chunks.clear();
            rm_error ended = {};
            host_call(ecs, ecs->end_query, nullptr, 0, nullptr, &ended);
            luaL_error(L, "entities.query: %s", error.message);
        }

        if (!query->collect_error.empty())
        {
            query->chunks.clear();
            rm_error ended = {};
            host_call(ecs, ecs->end_query, nullptr, 0, nullptr, &ended);
            luaL_error(L, "entities.query: %s", query->collect_error.c_str());
        }

        // A narrowed query's entities, each as a chunk of one row: the host is asked where each component is
        for (uint64_t entity : query->found)
        {
            RmChunk chunk;
            chunk.entities.push_back(entity);
            for (int32_t component : query->shape->components)
            {
                chunk.columns.push_back(reinterpret_cast<const uint8_t*>(static_cast<intptr_t>(ask_host(L, ecs, ecs->locate, entity, component))));
                chunk.strides.push_back(0);
            }
            query->chunks.push_back(std::move(chunk));
        }
        query->found.clear();

        query->open = true;
        query->chunk = 0;
        query->row = -1;
        ecs->open.push_back(query);
    }

    // The loop step: for cell in query, and for cell, a, b in query:select("a", "b")
    int query_step(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(luaL_checkudata(L, 1, QueryMeta));
        if (!query->open)
            collect(L, query);

        query->row++;
        while (query->chunk < query->chunks.size() && query->row >= static_cast<int>(query->chunks[query->chunk].entities.size()))
        {
            query->chunk++;
            query->row = 0;
        }

        if (query->chunk >= query->chunks.size())
        {
            close_query(L, query);
            lua_pushnil(L);
            return 1;
        }

        lua_pushvalue(L, 1);   // the cursor is the query itself: one object, moved along
        if (query->selected.empty())
            return 1;

        luaL_checkstack(L, static_cast<int>(query->selected.size()), "too many selected fields");
        for (const auto& field : query->selected)
        {
            const uint8_t* p = row_address(L, query, field.column, field.offset);
            if (field.kind == K_STRUCT)
                push_struct_value(L, field.nested, p, true);   // a loop variable must outlive the step
            else
                push_field(L, query->ecs, field.kind, p, field.bias);
        }
        return 1 + static_cast<int>(query->selected.size());
    }

    // cell.full_cell_id: the one sub-view this query has for that place, made on first use
    void push_subview(lua_State* L, int queryIndex, RmQuery* query, uint16_t column, uint32_t offset, const RmStruct* type)
    {
        lua_getiuservalue(L, queryIndex, 1);
        lua_Integer key = (static_cast<lua_Integer>(column) << 32) | offset;
        lua_rawgeti(L, -1, key);
        if (lua_isnil(L, -1))
        {
            lua_pop(L, 1);
            auto* view = static_cast<RmSubView*>(lua_newuserdatauv(L, sizeof(RmSubView), 1));
            *view = { query, column, offset, type };
            lua_pushvalue(L, queryIndex);
            lua_setiuservalue(L, -2, 1);
            luaL_setmetatable(L, SubViewMeta);
            lua_pushvalue(L, -1);
            lua_rawseti(L, -3, key);
        }
        lua_remove(L, -2);
    }

    int query_keep(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(luaL_checkudata(L, 1, QueryMeta));
        if (!query->open || query->row < 0)
            return luaL_error(L, "keep: the query has ended");
        auto* entity = static_cast<RmEntity*>(lua_newuserdatauv(L, sizeof(RmEntity), 0));
        *entity = { query->ecs, query->shape, query->chunks[query->chunk].entities[static_cast<size_t>(query->row)] };
        luaL_setmetatable(L, EntityMeta);
        return 1;
    }

    void push_field_ref(lua_State* L, const RmShape* shape, uint16_t column, uint32_t offset, const RmField* field)
    {
        auto* ref = static_cast<RmFieldRef*>(lua_newuserdatauv(L, sizeof(RmFieldRef), 0));
        *ref = { shape, column, offset + field->offset, field->kind, field->nested, field->indexed, field->bias };
        luaL_setmetatable(L, FieldMeta);
    }

    // Flag.label: the field itself, so that a name the shape has not is an error where it is written
    int shape_index(lua_State* L)
    {
        auto* shape = static_cast<const RmShape*>(lua_touserdata(L, 1));
        const RmField* field = find_field(L, shape->fields_ref, 2);
        if (field == nullptr)
            return luaL_error(L, "this shape has no field '%s'", lua_tostring(L, 2) != nullptr ? lua_tostring(L, 2) : "?");
        push_field_ref(L, shape, field->column, 0, field);
        return 1;
    }

    // Flag.position.z: a member of a struct field
    int field_index(lua_State* L)
    {
        auto* ref = static_cast<const RmFieldRef*>(lua_touserdata(L, 1));
        const char* key = lua_tostring(L, 2);
        if (ref->kind != K_STRUCT)
            return luaL_error(L, "this field is not a struct, so it has no member '%s'", key != nullptr ? key : "?");
        const RmField* member = find_field(L, ref->nested->fields_ref, 2);
        if (member == nullptr)
            return luaL_error(L, "%s has no field '%s'", ref->nested->name.c_str(), key != nullptr ? key : "?");
        push_field_ref(L, ref->shape, ref->column, ref->offset, member);
        return 1;
    }

    int query_select(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(luaL_checkudata(L, 1, QueryMeta));
        if (query->open)
            return luaL_error(L, "select: the query is running");
        query->selected.clear();
        for (int i = 2; i <= lua_gettop(L); i++)
        {
            auto* ref = static_cast<const RmFieldRef*>(luaL_testudata(L, i, FieldMeta));
            if (ref == nullptr)
                return luaL_error(L, "select takes fields, not %s: write the field as a member of its shape, such as Flag.label", luaL_typename(L, i));
            if (ref->shape != query->shape)
                return luaL_error(L, "select: a field of another shape than the one queried");
            query->selected.push_back({ ref->column, ref->offset, ref->kind, ref->nested, ref->bias });
        }
        lua_pushvalue(L, 1);
        return 1;
    }

    int query_index(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(lua_touserdata(L, 1));
        const void* name = lua_type(L, 2) == LUA_TSTRING ? lua_topointer(L, 2) : nullptr;
        const RmField* field = nullptr;
        for (int i = 0; i < RmQuery::Remembered && name != nullptr; i++)
            if (query->read_name[i] == name)
            {
                field = query->read_field[i];
                break;
            }
        if (field == nullptr)
        {
            field = find_field(L, query->shape->fields_ref, 2);
            if (field != nullptr && name != nullptr && lua_rawlen(L, 2) <= 40)
            {
                query->read_name[query->read_next] = name;
                query->read_field[query->read_next] = field;
                query->read_next = (query->read_next + 1) % RmQuery::Remembered;
            }
        }
        if (field != nullptr)
        {
            if (field->kind == K_STRUCT)
            {
                row_address(L, query, field->column, field->offset);
                push_subview(L, 1, query, field->column, field->offset, field->nested);
            }
            else
                push_field(L, query->ecs, field->kind, row_address(L, query, field->column, field->offset), field->bias);
            return 1;
        }

        const char* key = lua_tostring(L, 2);
        if (key != nullptr && std::strcmp(key, "keep") == 0) { lua_pushcfunction(L, query_keep); return 1; }
        if (key != nullptr && std::strcmp(key, "select") == 0) { lua_pushcfunction(L, query_select); return 1; }
        if (key != nullptr && std::strcmp(key, "as") == 0) { lua_pushcfunction(L, entity_as); return 1; }
        if (key != nullptr && std::strcmp(key, "in_scope") == 0) { lua_pushcfunction(L, query_in_scope); return 1; }
        if (key != nullptr && std::strcmp(key, "in_dimension") == 0) { lua_pushcfunction(L, query_in_dimension); return 1; }
        return luaL_error(L, "this shape has no field '%s'", key != nullptr ? key : "?");
    }

    int query_gc(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(lua_touserdata(L, 1));
        close_query(L, query);
        query->~RmQuery();
        return 0;
    }

    // The bytes and type of a struct operand: a sub-view of a row, or a value of its own. Null for anything else
    const uint8_t* struct_bytes(lua_State* L, int index, const RmStruct** type)
    {
        if (auto* view = static_cast<RmSubView*>(luaL_testudata(L, index, SubViewMeta)))
        {
            *type = view->type;
            return row_address(L, view->query, view->column, view->offset);
        }
        if (auto* value = static_cast<RmStructValue*>(luaL_testudata(L, index, ValueMeta)))
        {
            *type = value->type;
            return reinterpret_cast<const uint8_t*>(value + 1);
        }
        return nullptr;
    }

    int struct_copy(lua_State* L)
    {
        const RmStruct* type = nullptr;
        const uint8_t* bytes = struct_bytes(L, 1, &type);
        luaL_argcheck(L, bytes != nullptr, 1, "a struct expected");
        push_struct_value(L, type, bytes, false);   // the mod's own from here on
        return 1;
    }

    // Shared by the sub-view and the value: a field one level in
    int struct_index(lua_State* L)
    {
        const RmStruct* type = nullptr;
        const uint8_t* bytes = struct_bytes(L, 1, &type);
        if (const RmField* field = find_field(L, type->fields_ref, 2))
        {
            if (field->kind != K_STRUCT)
                push_field(L, type->ecs, field->kind, bytes + field->offset, field->bias);
            else if (auto* view = static_cast<RmSubView*>(luaL_testudata(L, 1, SubViewMeta)))
            {
                lua_getiuservalue(L, 1, 1);
                push_subview(L, lua_gettop(L), view->query, view->column, view->offset + field->offset, field->nested);
            }
            else
                push_struct_value(L, field->nested, bytes + field->offset, true);
            return 1;
        }

        const char* key = lua_tostring(L, 2);
        if (key != nullptr && std::strcmp(key, "copy") == 0) { lua_pushcfunction(L, struct_copy); return 1; }
        return luaL_error(L, "%s has no field '%s'", type->name.c_str(), key != nullptr ? key : "?");
    }

    int struct_eq(lua_State* L)
    {
        const RmStruct* a = nullptr;
        const RmStruct* b = nullptr;
        const uint8_t* left = struct_bytes(L, 1, &a);
        const uint8_t* right = struct_bytes(L, 2, &b);
        lua_pushboolean(L, left != nullptr && right != nullptr && a == b && std::memcmp(left, right, a->size) == 0);
        return 1;
    }

    void write_value(lua_State* L, RmEcs* ecs, const RmField* field, uint8_t* p, int valueIndex, const char* name);

    // A whole struct: from a table of its fields, the ones left out zero, or from a view or a copy of the same struct.
    // Nothing is written unless all of it can be
    void write_struct(lua_State* L, RmEcs* ecs, const RmStruct* type, uint8_t* p, int valueIndex, const char* name)
    {
        valueIndex = lua_absindex(L, valueIndex);
        const RmStruct* given = nullptr;
        if (const uint8_t* bytes = struct_bytes(L, valueIndex, &given))
        {
            if (given != type)
                luaL_error(L, "%s is a %s, got a %s", name, type->name.c_str(), given->name.c_str());
            std::memmove(p, bytes, type->size);
            return;
        }
        if (!lua_istable(L, valueIndex))
            luaL_error(L, "%s is a %s: give a table of its fields or another %s, got %s", name, type->name.c_str(), type->name.c_str(), luaL_typename(L, valueIndex));

        std::vector<uint8_t> built(type->size, 0);
        lua_pushnil(L);
        while (lua_next(L, valueIndex) != 0)
        {
            int value = lua_gettop(L);
            bool named = lua_type(L, value - 1) == LUA_TSTRING;
            const RmField* field = named ? find_field(L, type->fields_ref, value - 1) : nullptr;
            if (field == nullptr)
                luaL_error(L, "%s: %s has no field '%s'", name, type->name.c_str(), named ? lua_tostring(L, value - 1) : "?");
            write_value(L, ecs, field, built.data() + field->offset, value, lua_tostring(L, value - 1));
            lua_pop(L, 1);
        }
        std::memcpy(p, built.data(), type->size);
    }

    // Any field: a struct whole, anything else by its kind
    void write_value(lua_State* L, RmEcs* ecs, const RmField* field, uint8_t* p, int valueIndex, const char* name)
    {
        if (field->kind == K_STRUCT)
            write_struct(L, ecs, field->nested, p, valueIndex, name);
        else
            write_field(L, ecs, field->kind, p, valueIndex, name, field->bias);
    }

    // view.member = value, into the host's memory at the cursor's row; copy.member = value, into the mod's own copy
    int struct_newindex(lua_State* L)
    {
        const RmStruct* type = nullptr;
        auto* bytes = const_cast<uint8_t*>(struct_bytes(L, 1, &type));
        const char* key = lua_tostring(L, 2);
        if (auto* value = static_cast<RmStructValue*>(luaL_testudata(L, 1, ValueMeta)); value != nullptr && value->frozen)
            return luaL_error(L, "this %s is a copy, so writing '%s' would change nothing but the copy: assign the whole struct to the entity's field, or :copy() it for one of your own",
                type->name.c_str(), key != nullptr ? key : "?");
        const RmField* field = find_field(L, type->fields_ref, 2);
        if (field == nullptr)
            return luaL_error(L, "%s has no field '%s'", type->name.c_str(), key != nullptr ? key : "?");
        write_value(L, type->ecs, field, bytes + field->offset, 3, key);
        return 0;
    }

    // What readym.struct returns: Vector3{ x = 1 } or Vector3() is a value of the mod's own, the fields left out zero
    int struct_new(lua_State* L)
    {
        auto* type = static_cast<const RmStruct*>(lua_touserdata(L, lua_upvalueindex(1)));
        bool given = !lua_isnoneornil(L, 1);
        lua_settop(L, 1);
        push_struct_value(L, type, nullptr, false);
        if (given)
        {
            auto* value = static_cast<RmStructValue*>(lua_touserdata(L, 2));
            write_struct(L, type->ecs, type, reinterpret_cast<uint8_t*>(value + 1), 1, type->name.c_str());
        }
        return 1;
    }

    // One of the two internal host functions that take an entity: locate (with a component) or is_alive
    int64_t ask_host(lua_State* L, RmEcs* ecs, const RmFnDesc& fn, uint64_t entity, int32_t component)
    {
        rm_value args[2] = {};
        args[0].kind = RM_I64;
        args[0].i = static_cast<int64_t>(entity);
        args[1].kind = RM_I32;
        args[1].i = component;
        rm_value ret = {};
        rm_error error = {};
        rm_call call = {};
        call.fn = fn.fn;
        call.caller = ecs->instance;
        call.argc = fn.argc;
        call.retc = 1;
        call.args = args;
        call.rets = &ret;
        call.error = &error;
        if (ecs->instance->host->invoke(&call) != RM_OK)
        {
            error.message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
            luaL_error(L, "%s: %s", fn.name, error.message);
        }
        return ret.i;
    }

    int entity_is_alive(lua_State* L)
    {
        auto* entity = static_cast<RmEntity*>(luaL_checkudata(L, 1, EntityMeta));
        lua_pushboolean(L, ask_host(L, entity->ecs, entity->ecs->is_alive, entity->entity, 0) != 0);
        return 1;
    }

    int entity_index(lua_State* L)
    {
        auto* entity = static_cast<RmEntity*>(lua_touserdata(L, 1));
        if (const RmField* field = find_field(L, entity->shape->fields_ref, 2))
        {
            auto address = ask_host(L, entity->ecs, entity->ecs->locate, entity->entity, entity->shape->components[field->column]);
            if (address == 0)
                return luaL_error(L, "the entity is gone");
            auto* p = reinterpret_cast<const uint8_t*>(static_cast<intptr_t>(address)) + field->offset;
            if (field->kind == K_STRUCT)
                push_struct_value(L, field->nested, p, true);   // no row to view: a kept entity's struct is a copy
            else
                push_field(L, entity->ecs, field->kind, p, field->bias);
            return 1;
        }

        const char* key = lua_tostring(L, 2);
        if (key != nullptr && std::strcmp(key, "is_alive") == 0) { lua_pushcfunction(L, entity_is_alive); return 1; }
        if (key != nullptr && std::strcmp(key, "as") == 0) { lua_pushcfunction(L, entity_as); return 1; }
        return luaL_error(L, "this shape has no field '%s'", key != nullptr ? key : "?");
    }

    int entity_eq(lua_State* L)
    {
        auto* a = static_cast<RmEntity*>(luaL_testudata(L, 1, EntityMeta));
        auto* b = static_cast<RmEntity*>(luaL_testudata(L, 2, EntityMeta));
        lua_pushboolean(L, a != nullptr && b != nullptr && a->entity == b->entity);
        return 1;
    }

    // The value at valueIndex as the key of an indexed field: its number, or a string's identifier
    int64_t key_of(lua_State* L, RmEcs* ecs, uint8_t kind, int valueIndex, const char* name)
    {
        uint8_t bytes[8] = {};
        write_field(L, ecs, kind, bytes, valueIndex, name);
        switch (kind)
        {
            case K_I8: return read<int8_t>(bytes);
            case K_U8: return read<uint8_t>(bytes);
            case K_I16: return read<int16_t>(bytes);
            case K_U16: return read<uint16_t>(bytes);
            case K_I32: return read<int32_t>(bytes);
            case K_U32: case K_STRING: return read<uint32_t>(bytes);
            default: return read<int64_t>(bytes);
        }
    }

    bool recipe_changed(const rm_write_recipe* recipe, const uint8_t* stored, const uint8_t* value)
    {
        if (recipe->test == RM_TEST_SCALAR && recipe->value_size == 4)
        {
            float a = read<float>(stored), b = read<float>(value);
            return (a == 0) != (b == 0) || std::fabs(a - b) > recipe->tolerance;
        }
        if (recipe->test == RM_TEST_SCALAR)
        {
            double a = read<double>(stored), b = read<double>(value);
            return (a == 0) != (b == 0) || std::fabs(a - b) > recipe->tolerance;
        }
        if (recipe->test == RM_TEST_VECTOR)
        {
            float squared = 0;
            for (int i = 0; i < recipe->value_size / 4; i++)
            {
                float a = read<float>(stored + i * 4), b = read<float>(value + i * 4);
                if ((a == 0) != (b == 0))
                    return true;
                squared += (a - b) * (a - b);
            }
            return squared > recipe->tolerance;
        }
        return std::memcmp(stored, value, recipe->value_size) != 0;
    }

    void set_bit(uint8_t* mask, int size, int bit)
    {
        uint64_t bits = 0;
        std::memcpy(&bits, mask, static_cast<size_t>(size));
        bits |= uint64_t{1} << bit;
        std::memcpy(mask, &bits, static_cast<size_t>(size));
    }

    // The host's rule for a write, applied as the host says it: the routine, once, for every field of every shape. The
    // same as RmWriteRecipe.Apply in the C# runtime and in the host
    void apply_recipe(const rm_write_recipe* recipe, uint8_t* row, uint8_t* times, const uint8_t* value)
    {
        uint8_t* stored = row + recipe->value_offset;
        if (recipe_changed(recipe, stored, value))
        {
            std::memcpy(stored, value, recipe->value_size);
            if (recipe->mask_size != 0)
            {
                set_bit(row + recipe->dirty_offset, recipe->mask_size, recipe->bit);
                if (recipe->api_offset >= 0)
                    set_bit(row + recipe->api_offset, recipe->mask_size, recipe->bit);
            }
        }
        if (recipe->time_component >= 0 && times != nullptr)
            std::memcpy(times + recipe->time_offset, reinterpret_cast<const void*>(static_cast<intptr_t>(recipe->clock)), sizeof(uint32_t));
    }

    // Any field of an entity: an indexed one goes to the host, which holds the index; one with a write recipe is written
    // by it, in place when a cursor is on the entity's row and through the host when not; the rest into memory at base
    void write_any(lua_State* L, RmEcs* ecs, uint64_t entity, int32_t component, const RmField* field, uint8_t* base, int valueIndex, const char* name,
        RmQuery* cursor = nullptr)
    {
        if (field->recipe != nullptr)
        {
            uint8_t value[16] = {};
            if (field->kind == K_STRUCT)
            {
                if (field->nested->size > sizeof value)
                    luaL_error(L, "%s is too large a value to write", name);
                write_struct(L, ecs, field->nested, value, valueIndex, name);
            }
            else
                write_field(L, ecs, field->kind, value, valueIndex, name, field->bias);

            if (cursor != nullptr)
            {
                uint8_t* times = field->times_column > 0
                    ? const_cast<uint8_t*>(row_address(L, cursor, static_cast<uint16_t>(field->times_column - 1), 0))
                    : nullptr;
                apply_recipe(field->recipe, base, times, value);
                return;
            }

            rm_value args[4] = {};
            args[0].kind = RM_I64;
            args[0].i = static_cast<int64_t>(entity);
            args[1].kind = RM_I32;
            args[1].i = component;
            args[2].kind = RM_I64;
            args[2].i = static_cast<int64_t>(reinterpret_cast<intptr_t>(field->recipe));
            args[3].kind = RM_I64;
            args[3].i = static_cast<int64_t>(reinterpret_cast<intptr_t>(&value[0]));
            rm_error error = {};
            if (!host_call(ecs, ecs->write, args, 4, nullptr, &error))
                luaL_error(L, "%s could not be written: %s", name, error.message);
            return;
        }

        if (field->read_only)
            luaL_error(L, "%s is held in a component of the SDK before, which SDK 2.0 mods read and cannot write yet", name);

        if (!field->indexed)
        {
            write_value(L, ecs, field, base + field->offset, valueIndex, name);
            return;
        }

        rm_value args[4] = {};
        args[0].kind = RM_I64;
        args[0].i = static_cast<int64_t>(entity);
        args[1].kind = RM_I32;
        args[1].i = component;
        args[2].kind = RM_I32;
        args[2].i = field->offset;
        args[3].kind = RM_I64;
        args[3].i = key_of(L, ecs, field->kind, valueIndex, name);
        rm_error error = {};
        if (!host_call(ecs, ecs->write_indexed, args, 4, nullptr, &error))
            luaL_error(L, "%s could not be written: %s", name, error.message);
    }

    // The entity an argument names: a query's cursor on its row, or a kept entity
    uint64_t entity_at(lua_State* L, int index, const char* what)
    {
        if (auto* query = static_cast<RmQuery*>(luaL_testudata(L, index, QueryMeta)))
        {
            if (!query->open || query->row < 0)
                luaL_error(L, "%s: the query has ended", what);
            return query->chunks[query->chunk].entities[static_cast<size_t>(query->row)];
        }
        if (auto* entity = static_cast<RmEntity*>(luaL_testudata(L, index, EntityMeta)))
            return entity->entity;
        luaL_error(L, "%s: an entity expected, a query's cursor or a kept entity", what);
        return 0;
    }

    void push_entity(lua_State* L, RmEcs* ecs, const RmShape* shape, uint64_t id)
    {
        auto* entity = static_cast<RmEntity*>(lua_newuserdatauv(L, sizeof(RmEntity), 0));
        *entity = { ecs, shape, id };
        luaL_setmetatable(L, EntityMeta);
    }

    // entity:as(Shape): the same entity read as a mixin it holds or another shape it is; nil when it is neither
    int entity_as(lua_State* L)
    {
        RmEcs* ecs = nullptr;
        if (auto* query = static_cast<RmQuery*>(luaL_testudata(L, 1, QueryMeta))) ecs = query->ecs;
        else if (auto* kept = static_cast<RmEntity*>(luaL_testudata(L, 1, EntityMeta))) ecs = kept->ecs;
        uint64_t id = entity_at(L, 1, "as");
        auto* shape = static_cast<const RmShape*>(luaL_checkudata(L, 2, ShapeMeta));
        for (int32_t component : shape->components)
        {
            if (ask_host(L, ecs, ecs->locate, id, component) == 0)
            {
                lua_pushnil(L);
                return 1;
            }
        }
        push_entity(L, ecs, shape, id);
        return 1;
    }

    // entities.find(Flag.label, "Flag 2"): the entity whose indexed field holds the value, kept; nil when none does
    int entities_find(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        auto* ref = static_cast<const RmFieldRef*>(luaL_testudata(L, 1, FieldMeta));
        if (ref == nullptr)
            return luaL_error(L, "entities.find takes a field and a value: write the field as a member of its shape, such as Flag.label");
        if (!ref->indexed)
            return luaL_error(L, "entities.find: that field is not indexed: its shape's options name the fields that are");

        rm_value args[3] = {};
        args[0].kind = RM_I32;
        args[0].i = ref->shape->components[ref->column];
        args[1].kind = RM_I32;
        args[1].i = ref->offset;
        args[2].kind = RM_I64;
        args[2].i = key_of(L, ecs, ref->kind, 2, "the value");
        rm_value ret = {};
        rm_error error = {};
        if (!host_call(ecs, ecs->find, args, 3, &ret, &error))
            return luaL_error(L, "entities.find: %s", error.message);
        if (ret.i == 0)
            lua_pushnil(L);
        else
            push_entity(L, ecs, ref->shape, static_cast<uint64_t>(ret.i));
        return 1;
    }

    // What the host calls for a handler: the entity's identity. The mod's function gets it as a kept entity of the shape
    int handler_thunk(lua_State* L)
    {
        auto* ecs = static_cast<RmEcs*>(lua_touserdata(L, lua_upvalueindex(1)));
        auto* shape = static_cast<const RmShape*>(lua_touserdata(L, lua_upvalueindex(2)));
        lua_pushvalue(L, lua_upvalueindex(3));
        push_entity(L, ecs, shape, static_cast<uint64_t>(lua_tointeger(L, 1)));
        lua_call(L, 1, 0);
        return 0;
    }

    // entities.on_created(Shape, fn) and entities.on_deleted(Shape, fn): a subscription, which entities.off ends
    int entities_on(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        bool created = lua_toboolean(L, lua_upvalueindex(2)) != 0;
        auto* shape = static_cast<const RmShape*>(luaL_checkudata(L, 1, ShapeMeta));
        luaL_checktype(L, 2, LUA_TFUNCTION);

        lua_pushlightuserdata(L, ecs);
        lua_pushlightuserdata(L, const_cast<RmShape*>(shape));
        lua_pushvalue(L, 2);
        lua_pushcclosure(L, handler_thunk, 3);
        int ref = luaL_ref(L, LUA_REGISTRYINDEX);   // the host releases it when the subscription ends

        rm_value args[2] = {};
        args[0].kind = RM_I32;
        args[0].i = shape->components[0];   // a shape's own component, or a mixin's
        args[1].kind = RM_REF;
        args[1].i = ref;
        rm_value ret = {};
        rm_error error = {};
        if (!host_call(ecs, created ? ecs->on_created : ecs->on_deleted, args, 2, &ret, &error))
            return luaL_error(L, "entities.%s: %s", created ? "on_created" : "on_deleted", error.message);
        lua_pushinteger(L, ret.i);
        return 1;
    }

    int entities_off(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        rm_value arg = {};
        arg.kind = RM_I32;
        arg.i = luaL_checkinteger(L, 1);
        rm_error error = {};
        if (!host_call(ecs, ecs->off_entity, &arg, 1, nullptr, &error))
            return luaL_error(L, "entities.off: %s", error.message);
        return 0;
    }

    // query:in_scope(entity): only what that scope holds. query:in_dimension(id): only that dimension
    int query_in_scope(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(luaL_checkudata(L, 1, QueryMeta));
        if (query->open)
            return luaL_error(L, "in_scope: the query is running");
        query->scope = entity_at(L, 2, "in_scope");
        lua_pushvalue(L, 1);
        return 1;
    }

    int query_in_dimension(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(luaL_checkudata(L, 1, QueryMeta));
        if (query->open)
            return luaL_error(L, "in_dimension: the query is running");
        query->dimension = luaL_checkinteger(L, 2);
        luaL_argcheck(L, query->dimension >= 0, 2, "a dimension's id is not negative");
        lua_pushvalue(L, 1);
        return 1;
    }

    // entities.scope_of(entity, Shape): the scope the entity is in, as that shape; nil when it is in none, or in
    // another kind of scope
    int entities_scope_of(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        uint64_t id = entity_at(L, 1, "entities.scope_of");
        auto* shape = static_cast<const RmShape*>(luaL_checkudata(L, 2, ShapeMeta));
        rm_value arg = {};
        arg.kind = RM_I64;
        arg.i = static_cast<int64_t>(id);
        rm_value ret = {};
        rm_error error = {};
        if (!host_call(ecs, ecs->scope_of, &arg, 1, &ret, &error))
            return luaL_error(L, "entities.scope_of: %s", error.message);
        auto scope = static_cast<uint64_t>(ret.i);
        if (scope == 0 || ask_host(L, ecs, ecs->locate, scope, shape->components[0]) == 0)
            lua_pushnil(L);
        else
            push_entity(L, ecs, shape, scope);
        return 1;
    }

    // entities.make_resident, end_residency and is_resident: upvalue 2 says which
    int entities_resident(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        auto which = lua_tointeger(L, lua_upvalueindex(2));
        static const char* const names[] = { "make_resident", "end_residency", "is_resident" };
        rm_value arg = {};
        arg.kind = RM_I64;
        arg.i = static_cast<int64_t>(entity_at(L, 1, names[which]));
        rm_value ret = {};
        rm_error error = {};
        const RmFnDesc& fn = which == 0 ? ecs->make_resident : which == 1 ? ecs->end_residency : ecs->is_resident;
        if (!host_call(ecs, fn, &arg, 1, &ret, &error))
            return luaL_error(L, "entities.%s: %s", names[which], error.message);
        if (which != 2)
            return 0;
        lua_pushboolean(L, ret.i != 0);
        return 1;
    }

    // cursor.field = value: straight into the host's memory, at the row the cursor is on
    int query_newindex(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(lua_touserdata(L, 1));
        const char* key = lua_tostring(L, 2);
        const RmField* field = find_field(L, query->shape->fields_ref, 2);
        if (field == nullptr)
            return luaL_error(L, "this shape has no field '%s'", key != nullptr ? key : "?");
        write_any(L, query->ecs, query->chunks[query->chunk].entities[static_cast<size_t>(query->row)], query->shape->components[field->column], field,
            const_cast<uint8_t*>(row_address(L, query, field->column, 0)), 3, key, query);
        return 0;
    }

    // entity.field = value, for a kept entity: the host says where the component is, each time
    int entity_newindex(lua_State* L)
    {
        auto* entity = static_cast<RmEntity*>(lua_touserdata(L, 1));
        const char* key = lua_tostring(L, 2);
        const RmField* field = find_field(L, entity->shape->fields_ref, 2);
        if (field == nullptr)
            return luaL_error(L, "this shape has no field '%s'", key != nullptr ? key : "?");
        auto address = ask_host(L, entity->ecs, entity->ecs->locate, entity->entity, entity->shape->components[field->column]);
        if (address == 0)
            return luaL_error(L, "the entity is gone");
        write_any(L, entity->ecs, entity->entity, entity->shape->components[field->column], field, reinterpret_cast<uint8_t*>(static_cast<intptr_t>(address)), 3, key);
        return 0;
    }

    // entities.create(shape [, { field = value, ... }]): a new entity, its fields zero but for those given
    int entities_create(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        auto* shape = static_cast<const RmShape*>(luaL_checkudata(L, 1, ShapeMeta));
        if (shape->shape_id < 0)
            return luaL_error(L, "entities.create: a mod cannot create entities of this shape");
        bool initial = !lua_isnoneornil(L, 2);
        if (initial)
            luaL_checktype(L, 2, LUA_TTABLE);

        rm_value arg = {};
        arg.kind = RM_I32;
        arg.i = shape->shape_id;
        rm_value ret = {};
        rm_error error = {};
        if (!host_call(ecs, ecs->create, &arg, 1, &ret, &error))
            return luaL_error(L, "entities.create: %s", error.message);
        auto created = static_cast<uint64_t>(ret.i);

        if (initial)
        {
            try
            {
                std::vector<uint8_t*> bases(shape->components.size(), nullptr);
                lua_pushnil(L);
                while (lua_next(L, 2) != 0)
                {
                    int value = lua_gettop(L);
                    const char* key = lua_type(L, value - 1) == LUA_TSTRING ? lua_tostring(L, value - 1) : "?";
                    const RmField* field = lua_type(L, value - 1) == LUA_TSTRING ? find_field(L, shape->fields_ref, value - 1) : nullptr;
                    if (field == nullptr)
                        luaL_error(L, "entities.create: this shape has no field '%s'", key);
                    if (bases[field->column] == nullptr)
                    {
                        auto address = ask_host(L, ecs, ecs->locate, created, shape->components[field->column]);
                        if (address == 0)
                            luaL_error(L, "entities.create: the new entity has no such component");
                        bases[field->column] = reinterpret_cast<uint8_t*>(static_cast<intptr_t>(address));
                    }
                    write_any(L, ecs, created, shape->components[field->column], field, bases[field->column], value, key);
                    lua_pop(L, 1);
                }
            }
            catch (...)
            {
                // A value that does not fit its field: the half-made entity does not stay behind
                rm_value gone = {};
                gone.kind = RM_I64;
                gone.i = static_cast<int64_t>(created);
                rm_value deleted = {};
                rm_error ignored = {};
                host_call(ecs, ecs->del, &gone, 1, &deleted, &ignored);
                throw;
            }
        }

        auto* entity = static_cast<RmEntity*>(lua_newuserdatauv(L, sizeof(RmEntity), 0));
        *entity = { ecs, shape, created };
        luaL_setmetatable(L, EntityMeta);
        return 1;
    }

    // entities.delete(cursor or kept entity): true when this call asked for it, false when it was gone or asked before.
    // While a query is open the host only records it, and applies it when the last query closes
    int entities_delete(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        uint64_t target = 0;
        if (auto* query = static_cast<RmQuery*>(luaL_testudata(L, 1, QueryMeta)))
        {
            if (!query->open || query->row < 0)
                return luaL_error(L, "entities.delete: the query has ended");
            target = query->chunks[query->chunk].entities[static_cast<size_t>(query->row)];
        }
        else if (auto* entity = static_cast<RmEntity*>(luaL_testudata(L, 1, EntityMeta)))
            target = entity->entity;
        else
            return luaL_argerror(L, 1, "an entity expected: a query's cursor or a kept entity");

        rm_value arg = {};
        arg.kind = RM_I64;
        arg.i = static_cast<int64_t>(target);
        rm_value ret = {};
        rm_error error = {};
        if (!host_call(ecs, ecs->del, &arg, 1, &ret, &error))
            return luaL_error(L, "entities.delete: %s", error.message);
        lua_pushboolean(L, ret.i != 0);
        return 1;
    }

    // readym.shape(name, fields): the shape the server read under that name from this mod's files, before any Lua ran.
    // The table is what the server read; at run time it only has to be there
    int readym_shape(lua_State* L)
    {
        const char* name = luaL_checkstring(L, 1);
        luaL_checktype(L, 2, LUA_TTABLE);
        lua_pushvalue(L, 1);
        lua_rawget(L, lua_upvalueindex(1));
        if (lua_isnil(L, -1))
            return luaL_error(L, "readym.shape: the server did not read %s from this mod: declare it in the entry file, with its fields written out as a table in the call", name);
        return 1;
    }

    // readym.mixin(name, fields): the mixin the server read under that name, as a shape to query by. A shape that
    // includes it shows its fields as its own
    int readym_mixin(lua_State* L)
    {
        const char* name = luaL_checkstring(L, 1);
        luaL_checktype(L, 2, LUA_TTABLE);
        lua_pushvalue(L, 1);
        lua_rawget(L, lua_upvalueindex(1));
        if (lua_isnil(L, -1))
            return luaL_error(L, "readym.mixin: the server did not read %s from this mod: declare it in the entry file, with its fields written out as a table in the call", name);
        return 1;
    }

    // readym.extend(shape, mixin): the server read it from this file and gave every entity of the shape the mixin, before
    // any Lua ran. At run time it only has to name the two
    int readym_extend(lua_State* L)
    {
        for (int i = 1; i <= 2; i++)
        {
            const char* name = luaL_checkstring(L, i);
            lua_pushvalue(L, i);
            lua_rawget(L, lua_upvalueindex(1));
            if (lua_isnil(L, -1))
                return luaL_error(L, "readym.extend: the server knows no %s %s", i == 1 ? "shape" : "mixin", name);
            lua_pop(L, 1);
        }
        return 0;
    }

    // readym.vector2(x, y), readym.vector3(x, y, z), readym.quaternion(x, y, z, w): a value of the core's struct, the
    // members left out zero
    int core_vector(lua_State* L)
    {
        static const char* const members[] = { "x", "y", "z", "w" };
        auto* type = static_cast<const RmStruct*>(lua_touserdata(L, lua_upvalueindex(1)));
        int count = static_cast<int>(lua_tointeger(L, lua_upvalueindex(2)));
        lua_settop(L, count);
        push_struct_value(L, type, nullptr, false);
        auto* bytes = reinterpret_cast<uint8_t*>(static_cast<RmStructValue*>(lua_touserdata(L, -1)) + 1);
        for (int i = 0; i < count; i++)
        {
            if (lua_isnil(L, i + 1))
                continue;
            lua_pushstring(L, members[i]);
            const RmField* field = find_field(L, type->fields_ref, lua_gettop(L));
            lua_pop(L, 1);
            if (field != nullptr)
                write_field(L, type->ecs, field->kind, bytes + field->offset, i + 1, members[i], field->bias);
        }
        return 1;
    }

    // readym.struct(name, fields): the struct the server read under that name, as a function that makes values of it
    int readym_struct(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        const char* name = luaL_checkstring(L, 1);
        luaL_checktype(L, 2, LUA_TTABLE);
        for (const auto& known : ecs->structs)
        {
            if (known.name == name)
            {
                lua_pushlightuserdata(L, const_cast<RmStruct*>(&known));
                lua_pushcclosure(L, struct_new, 1);
                return 1;
            }
        }
        return luaL_error(L, "readym.struct: the server did not read %s from this mod: declare it in the entry file, with its fields written out as a table in the call", name);
    }

    // readym.enum(name, values): the enum the server read under that name, as a table of its values that cannot be changed
    int readym_enum(lua_State* L)
    {
        const char* name = luaL_checkstring(L, 1);
        luaL_checktype(L, 2, LUA_TTABLE);
        lua_pushvalue(L, 1);
        lua_rawget(L, lua_upvalueindex(1));
        if (lua_isnil(L, -1))
            return luaL_error(L, "readym.enum: the server did not read %s from this mod: declare it in the entry file, with its values written out as a table in the call", name);
        return 1;
    }

    int enum_newindex(lua_State* L) { return luaL_error(L, "an enum's values cannot be changed"); }

    int enum_next(lua_State* L)
    {
        lua_settop(L, 2);
        if (lua_next(L, 1) != 0)
            return 2;
        lua_pushnil(L);
        return 1;
    }

    // pairs(Team): its values, which live behind the table a mod holds
    int enum_pairs(lua_State* L)
    {
        lua_pushcfunction(L, enum_next);
        lua_pushvalue(L, lua_upvalueindex(1));
        lua_pushnil(L);
        return 3;
    }

    // entities.query(shape)
    int entities_query(lua_State* L)
    {
        RmEcs* ecs = ecs_of(L);
        auto* shape = static_cast<const RmShape*>(luaL_checkudata(L, 1, ShapeMeta));
        if (!ecs->available)
            return luaL_error(L, "entities.query: this host exports no ECS");

        auto* query = new (lua_newuserdatauv(L, sizeof(RmQuery), 1)) RmQuery();
        query->ecs = ecs;
        query->shape = shape;
        lua_newtable(L);
        lua_setiuservalue(L, -2, 1);
        luaL_setmetatable(L, QueryMeta);
        return 1;
    }

    int shape_gc(lua_State* L)
    {
        static_cast<RmShape*>(lua_touserdata(L, 1))->~RmShape();
        return 0;
    }

    void metatable(lua_State* L, const char* name, lua_CFunction index, lua_CFunction eq, lua_CFunction gc, lua_CFunction call, lua_CFunction newindex = nullptr)
    {
        luaL_newmetatable(L, name);
        if (index != nullptr) { lua_pushcfunction(L, index); lua_setfield(L, -2, "__index"); }
        if (newindex != nullptr) { lua_pushcfunction(L, newindex); lua_setfield(L, -2, "__newindex"); }
        if (eq != nullptr) { lua_pushcfunction(L, eq); lua_setfield(L, -2, "__eq"); }
        if (gc != nullptr) { lua_pushcfunction(L, gc); lua_setfield(L, -2, "__gc"); }
        if (call != nullptr) { lua_pushcfunction(L, call); lua_setfield(L, -2, "__call"); }
        lua_pushboolean(L, 0);
        lua_setfield(L, -2, "__metatable");   // a mod cannot reach or replace it
        lua_pop(L, 1);
    }

    int strict_index(lua_State* L)
    {
        const char* key = lua_tostring(L, 2);
        return luaL_error(L, "%s has no '%s'", lua_tostring(L, lua_upvalueindex(1)), key != nullptr ? key : "?");
    }

    int strict_newindex(lua_State* L) { return luaL_error(L, "%s cannot be changed", lua_tostring(L, lua_upvalueindex(1))); }

    // The names of the flat table at flatIndex as a path of tables, pushed: "Oblivion.Door" is tree.Oblivion.Door. No
    // string names a shape in a mod's code, and a name that is not there raises where it is written
    void push_tree(lua_State* L, int flatIndex, const char* label)
    {
        flatIndex = lua_absindex(L, flatIndex);
        lua_newtable(L);
        int tree = lua_gettop(L);
        lua_newtable(L);   // every table of the tree, to be made strict once it is filled
        int made = lua_gettop(L);
        std::vector<std::string> paths{ label };
        lua_pushvalue(L, tree);
        lua_rawseti(L, made, 1);

        lua_pushnil(L);
        while (lua_next(L, flatIndex) != 0)
        {
            int value = lua_gettop(L);
            if (lua_type(L, value - 1) == LUA_TSTRING)
            {
                std::string name = lua_tostring(L, value - 1);
                std::string path = label;
                lua_pushvalue(L, tree);
                size_t start = 0;
                for (size_t dot = name.find('.'); dot != std::string::npos; dot = name.find('.', start))
                {
                    std::string part = name.substr(start, dot - start);
                    path += "." + part;
                    lua_pushlstring(L, part.data(), part.size());
                    lua_rawget(L, -2);
                    // A table with no metatable yet is a namespace made here; an enum, which has one, is a value
                    bool is_namespace = false;
                    if (lua_istable(L, -1))
                    {
                        if (lua_getmetatable(L, -1) != 0) lua_pop(L, 1);
                        else is_namespace = true;
                    }
                    if (!is_namespace)
                    {
                        // A value has that name: it stays, and what would be under it is not reached
                        if (!lua_isnil(L, -1)) { lua_settop(L, value); goto next; }
                        lua_pop(L, 1);
                        lua_newtable(L);
                        lua_pushlstring(L, part.data(), part.size());
                        lua_pushvalue(L, -2);
                        lua_rawset(L, -4);
                        paths.push_back(path);
                        lua_pushvalue(L, -1);
                        lua_rawseti(L, made, static_cast<lua_Integer>(paths.size()));
                    }
                    lua_remove(L, -2);
                    start = dot + 1;
                }
                std::string leaf = name.substr(start);
                lua_pushlstring(L, leaf.data(), leaf.size());
                lua_pushvalue(L, value);
                lua_rawset(L, -3);
                lua_settop(L, value);
            }
        next:
            lua_pop(L, 1);
        }

        for (size_t i = 0; i < paths.size(); i++)
        {
            lua_rawgeti(L, made, static_cast<lua_Integer>(i + 1));
            lua_newtable(L);
            lua_pushstring(L, paths[i].c_str());
            lua_pushcclosure(L, strict_index, 1);
            lua_setfield(L, -2, "__index");
            lua_pushstring(L, paths[i].c_str());
            lua_pushcclosure(L, strict_newindex, 1);
            lua_setfield(L, -2, "__newindex");
            lua_pushboolean(L, 0);
            lua_setfield(L, -2, "__metatable");
            lua_setmetatable(L, -2);
            lua_pop(L, 1);
        }
        lua_settop(L, tree);
    }

    // [internalIndex].ecs.<name> into a descriptor; false when the host exports none
    bool internal_fn(lua_State* L, int internalIndex, const char* name, RmFnDesc* desc)
    {
        lua_getfield(L, internalIndex, "ecs");
        if (!lua_istable(L, -1)) { lua_pop(L, 1); return false; }
        lua_getfield(L, -1, name);
        bool found = lua_istable(L, -1);
        if (found)
            rm_read_desc(L, lua_gettop(L), "ecs", name, desc);
        lua_pop(L, 2);
        return found;
    }
}

RmEcs* rm_ecs_new(LuaModInstance* instance)
{
    auto* ecs = new RmEcs();
    ecs->instance = instance;
    return ecs;
}

void rm_ecs_delete(RmEcs* ecs) { delete ecs; }

void rm_ecs_close_queries(lua_State* L, RmEcs* ecs)
{
    while (!ecs->open.empty())
        close_query(L, ecs->open.back());
}

namespace
{
    // An entity that crossed a call as its identity, kept as the shape the call says it is; the identity itself when
    // the call names no shape this mod is shown
    int entity_from_id(lua_State* L)
    {
        auto* ecs = static_cast<RmEcs*>(lua_touserdata(L, lua_upvalueindex(1)));
        lua_pushvalue(L, 1);
        lua_rawget(L, lua_upvalueindex(2));
        auto* shape = static_cast<const RmShape*>(luaL_testudata(L, -1, ShapeMeta));
        if (shape == nullptr)
        {
            lua_pushvalue(L, 2);
            return 1;
        }
        push_entity(L, ecs, shape, static_cast<uint64_t>(lua_tointeger(L, 2)));
        return 1;
    }

    int entity_to_id(lua_State* L)
    {
        if (lua_isinteger(L, 1))
            lua_pushvalue(L, 1);
        else
            lua_pushinteger(L, static_cast<lua_Integer>(entity_at(L, 1, "a call")));
        return 1;
    }
}

void rm_ecs_install(lua_State* L, RmEcs* ecs, int readymIndex, int internalIndex, int shapesIndex)
{
    metatable(L, ShapeMeta, shape_index, nullptr, shape_gc, nullptr);
    metatable(L, FieldMeta, field_index, nullptr, nullptr, nullptr);
    metatable(L, QueryMeta, query_index, nullptr, query_gc, query_step, query_newindex);
    metatable(L, SubViewMeta, struct_index, struct_eq, nullptr, nullptr, struct_newindex);
    metatable(L, ValueMeta, struct_index, struct_eq, nullptr, nullptr, struct_newindex);
    metatable(L, EntityMeta, entity_index, entity_eq, nullptr, nullptr, entity_newindex);

    lua_newtable(L);
    ecs->strings_ref = luaL_ref(L, LUA_REGISTRYINDEX);

    if (internalIndex != 0)
    {
        ecs->available = internal_fn(L, internalIndex, "query", &ecs->query)
            && internal_fn(L, internalIndex, "locate", &ecs->locate)
            && internal_fn(L, internalIndex, "is_alive", &ecs->is_alive);

        // Each is there or not on its own: a host may export reads alone
        internal_fn(L, internalIndex, "create", &ecs->create);
        internal_fn(L, internalIndex, "delete", &ecs->del);
        internal_fn(L, internalIndex, "begin_query", &ecs->begin_query);
        internal_fn(L, internalIndex, "end_query", &ecs->end_query);
        internal_fn(L, internalIndex, "intern", &ecs->intern);
        internal_fn(L, internalIndex, "text_of", &ecs->text_of);
        internal_fn(L, internalIndex, "write_indexed", &ecs->write_indexed);
        internal_fn(L, internalIndex, "find", &ecs->find);
        internal_fn(L, internalIndex, "on_created", &ecs->on_created);
        internal_fn(L, internalIndex, "on_deleted", &ecs->on_deleted);
        internal_fn(L, internalIndex, "off_entity", &ecs->off_entity);
        internal_fn(L, internalIndex, "write", &ecs->write);
        internal_fn(L, internalIndex, "query_in_scope", &ecs->query_in_scope);
        internal_fn(L, internalIndex, "query_in_dimension", &ecs->query_in_dimension);
        internal_fn(L, internalIndex, "scope_of", &ecs->scope_of);
        internal_fn(L, internalIndex, "make_resident", &ecs->make_resident);
        internal_fn(L, internalIndex, "end_residency", &ecs->end_residency);
        internal_fn(L, internalIndex, "is_resident", &ecs->is_resident);
    }

    lua_newtable(L);   // readym.shapes
    int shapes = lua_gettop(L);
    if (shapesIndex != 0)
    {
        // Structs first, so a shape's field finds the one it names; a struct nesting another is described after it
        lua_getfield(L, shapesIndex, "structs");
        if (lua_istable(L, -1))
        {
            int structs = lua_gettop(L);
            lua_pushnil(L);
            while (lua_next(L, structs) != 0)
            {
                ecs->structs.emplace_back();
                ecs->structs.back().ecs = ecs;
                ecs->structs.back().name = luaL_checkstring(L, -2);
                lua_pop(L, 1);
            }

            for (auto& type : ecs->structs)
            {
                lua_getfield(L, structs, type.name.c_str());
                lua_getfield(L, -1, "size");
                type.size = static_cast<uint32_t>(lua_tointeger(L, -1));
                lua_pop(L, 1);
                lua_getfield(L, -1, "fields");
                read_fields(L, ecs, false, type.fields, &type.fields_ref);
                lua_pop(L, 2);
            }
        }
        lua_pop(L, 1);

        lua_getfield(L, shapesIndex, "shapes");
        if (lua_istable(L, -1))
        {
            int list = lua_gettop(L);
            lua_pushnil(L);
            while (lua_next(L, list) != 0)
            {
                int described = lua_gettop(L);
                auto* shape = new (lua_newuserdatauv(L, sizeof(RmShape), 0)) RmShape();
                luaL_setmetatable(L, ShapeMeta);
                int shapeIndex = lua_gettop(L);

                lua_getfield(L, described, "shape");
                if (lua_isinteger(L, -1))
                    shape->shape_id = static_cast<int>(lua_tointeger(L, -1));
                lua_pop(L, 1);

                lua_getfield(L, described, "components");
                lua_Integer count = luaL_len(L, -1);
                for (lua_Integer i = 1; i <= count; i++)
                {
                    lua_geti(L, -1, i);
                    shape->components.push_back(static_cast<int32_t>(lua_tointeger(L, -1)));
                    lua_pop(L, 1);
                }
                lua_pop(L, 1);

                lua_getfield(L, described, "fields");
                read_fields(L, ecs, true, shape->fields, &shape->fields_ref);
                lua_pop(L, 1);

                lua_pushvalue(L, described - 1);   // the shape's name
                lua_pushvalue(L, shapeIndex);
                lua_rawset(L, shapes);
                lua_pop(L, 2);   // the shape userdata and its description; the name stays for lua_next
            }
        }
        lua_pop(L, 1);
    }
    lua_pushvalue(L, shapes);
    lua_pushcclosure(L, readym_shape, 1);
    lua_setfield(L, readymIndex, "shape");

    lua_pushvalue(L, shapes);
    lua_pushcclosure(L, readym_mixin, 1);
    lua_setfield(L, readymIndex, "mixin");
    lua_pushvalue(L, shapes);
    lua_pushcclosure(L, readym_extend, 1);
    lua_setfield(L, readymIndex, "extend");

    // For the prelude alone, which takes them out of readym: an entity to and from the identity it crosses a call as
    lua_pushlightuserdata(L, ecs);
    lua_pushvalue(L, shapes);
    lua_pushcclosure(L, entity_from_id, 2);
    lua_setfield(L, readymIndex, "__entity_of");
    lua_pushcfunction(L, entity_to_id);
    lua_setfield(L, readymIndex, "__entity_id");

    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, readym_struct, 1);
    lua_setfield(L, readymIndex, "struct");

    // The core's vectors, when the host describes them
    static const struct { const char* type; const char* name; int members; } core[] = {
        { "ReadyM.Vector2", "vector2", 2 }, { "ReadyM.Vector3", "vector3", 3 }, { "ReadyM.Quaternion", "quaternion", 4 },
    };
    for (const auto& vector : core)
    {
        for (const auto& known : ecs->structs)
        {
            if (known.name != vector.type)
                continue;
            lua_pushlightuserdata(L, const_cast<RmStruct*>(&known));
            lua_pushinteger(L, vector.members);
            lua_pushcclosure(L, core_vector, 2);
            lua_setfield(L, readymIndex, vector.name);
        }
    }

    // Each enum as an empty table that reads through to its values and refuses writes
    lua_newtable(L);
    int enums = lua_gettop(L);
    if (shapesIndex != 0)
    {
        lua_getfield(L, shapesIndex, "enums");
        if (lua_istable(L, -1))
        {
            int list = lua_gettop(L);
            lua_pushnil(L);
            while (lua_next(L, list) != 0)
            {
                int values = lua_gettop(L);
                lua_newtable(L);                 // what the mod holds
                lua_newtable(L);                 // its metatable
                lua_pushvalue(L, values);
                lua_setfield(L, -2, "__index");
                lua_pushcfunction(L, enum_newindex);
                lua_setfield(L, -2, "__newindex");
                lua_pushvalue(L, values);
                lua_pushcclosure(L, enum_pairs, 1);
                lua_setfield(L, -2, "__pairs");
                lua_pushboolean(L, 0);
                lua_setfield(L, -2, "__metatable");
                lua_setmetatable(L, -2);
                lua_pushvalue(L, values - 1);    // the enum's name
                lua_insert(L, -2);
                lua_rawset(L, enums);
                lua_pop(L, 1);                   // the values; the name stays for lua_next
            }
        }
        lua_pop(L, 1);
    }
    // readym.enums: every enum by name, another mod's too, which this mod has no declaration to get it from
    push_tree(L, enums, "readym.enums");
    lua_setfield(L, readymIndex, "enums");
    lua_pushcclosure(L, readym_enum, 1);
    lua_setfield(L, readymIndex, "enum");

    // readym.structs: the same for structs, each as the function that makes a value of it
    lua_newtable(L);
    for (const auto& known : ecs->structs)
    {
        lua_pushlightuserdata(L, const_cast<RmStruct*>(&known));
        lua_pushcclosure(L, struct_new, 1);
        lua_setfield(L, -2, known.name.c_str());
    }
    push_tree(L, lua_gettop(L), "readym.structs");
    lua_setfield(L, readymIndex, "structs");
    lua_pop(L, 1);
    push_tree(L, lua_gettop(L), "readym.shapes");
    lua_setfield(L, readymIndex, "shapes");
    lua_pop(L, 1);

    lua_newtable(L);   // readym.entities
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_query, 1);
    lua_setfield(L, -2, "query");
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_create, 1);
    lua_setfield(L, -2, "create");
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_delete, 1);
    lua_setfield(L, -2, "delete");
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_find, 1);
    lua_setfield(L, -2, "find");
    lua_pushlightuserdata(L, ecs);
    lua_pushboolean(L, 1);
    lua_pushcclosure(L, entities_on, 2);
    lua_setfield(L, -2, "on_created");
    lua_pushlightuserdata(L, ecs);
    lua_pushboolean(L, 0);
    lua_pushcclosure(L, entities_on, 2);
    lua_setfield(L, -2, "on_deleted");
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_off, 1);
    lua_setfield(L, -2, "off");
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_scope_of, 1);
    lua_setfield(L, -2, "scope_of");
    static const char* const resident[] = { "make_resident", "end_residency", "is_resident" };
    for (int which = 0; which < 3; which++)
    {
        lua_pushlightuserdata(L, ecs);
        lua_pushinteger(L, which);
        lua_pushcclosure(L, entities_resident, 2);
        lua_setfield(L, -2, resident[which]);
    }
    lua_setfield(L, readymIndex, "entities");
}
