// readym.shapes and readym.entities: the ECS read from Lua, over the host's internal exports. One accessor serves every
// shape: a field is a column, an offset and a kind from the schema's __shapes, read straight from the host's memory.
#include <cstdint>
#include <cstring>
#include <deque>
#include <string>
#include <vector>

#include "rm_ecs.h"
#include "lauxlib.h"

namespace
{
    enum Kind : uint8_t { K_BOOL, K_I8, K_U8, K_I16, K_U16, K_I32, K_U32, K_I64, K_U64, K_F32, K_F64, K_STR256, K_STRUCT };

    struct RmStruct;

    // A field of a shape (column set) or of a nested struct (column unused): where its value is and what it is
    struct RmField
    {
        uint16_t column;
        uint32_t offset;
        uint8_t kind;
        const RmStruct* nested;   // K_STRUCT only
    };

    // A struct of several fields, as a component nests one. fields_ref: Lua table, field name -> RmField* (light)
    struct RmStruct
    {
        std::string name;
        uint32_t size = 0;
        int fields_ref = LUA_NOREF;
        std::deque<RmField> fields;
    };

    struct RmShape
    {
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
    };
}

// Everything the ECS binding keeps for one mod part
struct RmEcs
{
    LuaModInstance* instance = nullptr;
    RmFnDesc query{}, locate{}, is_alive{};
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
};

namespace
{
    const char* const ShapeMeta = "readym.shape";
    const char* const QueryMeta = "readym.query";
    const char* const SubViewMeta = "readym.struct_view";
    const char* const ValueMeta = "readym.struct";
    const char* const EntityMeta = "readym.entity";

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
            { "i64", K_I64 }, { "u64", K_U64 }, { "f32", K_F32 }, { "f64", K_F64 }, { "str256", K_STR256 },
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
            case K_STR256: push_str256(L, p); break;
            default: lua_pushnil(L); break;
        }
    }

    void push_struct_value(lua_State* L, const RmStruct* type, const uint8_t* bytes)
    {
        auto* value = static_cast<RmStructValue*>(lua_newuserdatauv(L, sizeof(RmStructValue) + type->size, 0));
        value->type = type;
        std::memcpy(value + 1, bytes, type->size);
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

        lua_pushlightuserdata(L, query);
        lua_pushcclosure(L, collect_chunk, 1);
        int ref = luaL_ref(L, LUA_REGISTRYINDEX);   // the host releases it when the query returns

        rm_value args[3] = {};
        args[0].kind = RM_I64;
        args[0].i = static_cast<int64_t>(reinterpret_cast<intptr_t>(query->shape->components.data()));
        args[1].kind = RM_I32;
        args[1].i = static_cast<int64_t>(query->shape->components.size());
        args[2].kind = RM_REF;
        args[2].i = ref;

        rm_error error = {};
        rm_call call = {};
        call.fn = ecs->query.fn;
        call.caller = ecs->instance;
        call.argc = 3;
        call.args = args;
        call.error = &error;
        if (ecs->instance->host->invoke(&call) != RM_OK)
        {
            error.message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
            query->chunks.clear();
            luaL_error(L, "entities.query: %s", error.message);
        }

        if (!query->collect_error.empty())
        {
            query->chunks.clear();
            luaL_error(L, "entities.query: %s", query->collect_error.c_str());
        }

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
                push_struct_value(L, field.nested, p);   // a loop variable must outlive the step
            else
                push_scalar(L, field.kind, p);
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

    // Resolves "a.b.c" against a shape to the leaf's column, offset and kind
    Selected resolve_path(lua_State* L, const RmShape* shape, const char* path)
    {
        Selected result{};
        int fields_ref = shape->fields_ref;
        const char* part = path;
        bool first = true;
        for (;;)
        {
            const char* dot = std::strchr(part, '.');
            lua_pushlstring(L, part, dot != nullptr ? static_cast<size_t>(dot - part) : std::strlen(part));
            const RmField* field = find_field(L, fields_ref, lua_gettop(L));
            lua_pop(L, 1);
            if (field == nullptr)
                luaL_error(L, "select: no field '%s'", path);
            if (first)
                result.column = field->column;
            first = false;
            result.offset += field->offset;
            result.kind = field->kind;
            result.nested = field->nested;
            if (dot == nullptr)
                return result;
            if (field->kind != K_STRUCT)
                luaL_error(L, "select: '%s' goes through a field that is not a struct", path);
            fields_ref = field->nested->fields_ref;
            part = dot + 1;
        }
    }

    int query_select(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(luaL_checkudata(L, 1, QueryMeta));
        if (query->open)
            return luaL_error(L, "select: the query is running");
        query->selected.clear();
        for (int i = 2; i <= lua_gettop(L); i++)
            query->selected.push_back(resolve_path(L, query->shape, luaL_checkstring(L, i)));
        lua_pushvalue(L, 1);
        return 1;
    }

    int query_index(lua_State* L)
    {
        auto* query = static_cast<RmQuery*>(lua_touserdata(L, 1));
        if (const RmField* field = find_field(L, query->shape->fields_ref, 2))
        {
            if (field->kind == K_STRUCT)
            {
                row_address(L, query, field->column, field->offset);
                push_subview(L, 1, query, field->column, field->offset, field->nested);
            }
            else
                push_scalar(L, field->kind, row_address(L, query, field->column, field->offset));
            return 1;
        }

        const char* key = lua_tostring(L, 2);
        if (key != nullptr && std::strcmp(key, "keep") == 0) { lua_pushcfunction(L, query_keep); return 1; }
        if (key != nullptr && std::strcmp(key, "select") == 0) { lua_pushcfunction(L, query_select); return 1; }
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
        push_struct_value(L, type, bytes);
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
                push_scalar(L, field->kind, bytes + field->offset);
            else if (auto* view = static_cast<RmSubView*>(luaL_testudata(L, 1, SubViewMeta)))
            {
                lua_getiuservalue(L, 1, 1);
                push_subview(L, lua_gettop(L), view->query, view->column, view->offset + field->offset, field->nested);
            }
            else
                push_struct_value(L, field->nested, bytes + field->offset);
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
                push_struct_value(L, field->nested, p);   // no row to view: a kept entity's struct is a copy
            else
                push_scalar(L, field->kind, p);
            return 1;
        }

        const char* key = lua_tostring(L, 2);
        if (key != nullptr && std::strcmp(key, "is_alive") == 0) { lua_pushcfunction(L, entity_is_alive); return 1; }
        return luaL_error(L, "this shape has no field '%s'", key != nullptr ? key : "?");
    }

    int entity_eq(lua_State* L)
    {
        auto* a = static_cast<RmEntity*>(luaL_testudata(L, 1, EntityMeta));
        auto* b = static_cast<RmEntity*>(luaL_testudata(L, 2, EntityMeta));
        lua_pushboolean(L, a != nullptr && b != nullptr && a->entity == b->entity);
        return 1;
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

    void metatable(lua_State* L, const char* name, lua_CFunction index, lua_CFunction eq, lua_CFunction gc, lua_CFunction call)
    {
        luaL_newmetatable(L, name);
        if (index != nullptr) { lua_pushcfunction(L, index); lua_setfield(L, -2, "__index"); }
        if (eq != nullptr) { lua_pushcfunction(L, eq); lua_setfield(L, -2, "__eq"); }
        if (gc != nullptr) { lua_pushcfunction(L, gc); lua_setfield(L, -2, "__gc"); }
        if (call != nullptr) { lua_pushcfunction(L, call); lua_setfield(L, -2, "__call"); }
        lua_pushboolean(L, 0);
        lua_setfield(L, -2, "__metatable");   // a mod cannot reach or replace it
        lua_pop(L, 1);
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

void rm_ecs_install(lua_State* L, RmEcs* ecs, int readymIndex, int internalIndex, int shapesIndex)
{
    metatable(L, ShapeMeta, nullptr, nullptr, shape_gc, nullptr);
    metatable(L, QueryMeta, query_index, nullptr, query_gc, query_step);
    metatable(L, SubViewMeta, struct_index, struct_eq, nullptr, nullptr);
    metatable(L, ValueMeta, struct_index, struct_eq, nullptr, nullptr);
    metatable(L, EntityMeta, entity_index, entity_eq, nullptr, nullptr);

    if (internalIndex != 0)
    {
        ecs->available = internal_fn(L, internalIndex, "query", &ecs->query)
            && internal_fn(L, internalIndex, "locate", &ecs->locate)
            && internal_fn(L, internalIndex, "is_alive", &ecs->is_alive);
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
    lua_setfield(L, readymIndex, "shapes");

    lua_newtable(L);   // readym.entities
    lua_pushlightuserdata(L, ecs);
    lua_pushcclosure(L, entities_query, 1);
    lua_setfield(L, -2, "query");
    lua_setfield(L, readymIndex, "entities");
}
