// Schema-driven calls both ways: readym.<module>.<fn> from the schema chunk, one generic C function and one descriptor
// per function; and the part's own exports, given with readym.provide and run for other parts' calls.
#include <climits>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>

#include "rm_runtime.h"
#include "rm_prelude.h"
#include "rm_ecs.h"
#include "lauxlib.h"

namespace
{
    uint32_t kind_of(lua_State* L, const char* text, bool allowVoid)
    {
        if (std::strncmp(text, "fn(", 3) == 0)
            return RM_REF;   // a function of the mod's, which the host calls back through the runtime's call
        if (std::strncmp(text, "bytes", 5) == 0)
            return RM_BYTES;   // a struct: its bytes here, and its members to a mod, which the prelude reads by the schema
        if (std::strncmp(text, "entity", 6) == 0)
            return RM_I64;     // an entity: its identity here, kept as its shape by the prelude

        static const struct { const char* name; uint32_t kind; } kinds[] = {
            { "bool", RM_BOOL }, { "i32", RM_I32 }, { "u32", RM_U32 }, { "i64", RM_I64 }, { "f64", RM_F64 }, { "str", RM_STR }, { "void", RM_VOID },
        };
        for (const auto& k : kinds)
            if (std::strcmp(text, k.name) == 0 && (allowVoid || k.kind != RM_VOID))
                return k.kind;
        luaL_error(L, "schema: unknown value kind '%s'", text);
        return RM_VOID;
    }

    const char* kind_name(uint32_t kind)
    {
        switch (kind)
        {
            case RM_BOOL: return "a boolean";
            case RM_I32: return "a 32-bit integer";
            case RM_U32: return "an unsigned 32-bit integer";
            case RM_I64: return "an integer";
            case RM_F64: return "a number";
            case RM_STR: return "a string";
            default: return "nothing";
        }
    }

    void to_value(lua_State* L, int index, uint32_t kind, rm_value* value, bool optional = false)
    {
        *value = {};
        if (optional && lua_isnil(L, index))
            return;   // RM_VOID: not given, so the implementation keeps what it has

        value->kind = kind;
        switch (kind)
        {
            case RM_BOOL:
                luaL_checktype(L, index, LUA_TBOOLEAN);
                value->i = lua_toboolean(L, index);
                break;
            case RM_I32:
            {
                lua_Integer v = luaL_checkinteger(L, index);
                luaL_argcheck(L, v >= INT32_MIN && v <= INT32_MAX, index, "out of range for a 32-bit integer");
                value->i = v;
                break;
            }
            case RM_U32:
            {
                lua_Integer v = luaL_checkinteger(L, index);
                luaL_argcheck(L, v >= 0 && v <= UINT32_MAX, index, "out of range for an unsigned 32-bit integer");
                value->i = v;
                break;
            }
            case RM_I64:
                value->i = luaL_checkinteger(L, index);
                break;
            case RM_F64:
                value->f = luaL_checknumber(L, index);
                break;
            case RM_STR:
            case RM_BYTES:
            {
                size_t length = 0;
                // borrowed: the string stays on this function's stack for the whole call
                value->p = luaL_checklstring(L, index, &length);
                luaL_argcheck(L, length <= UINT32_MAX, index, "string too long");
                value->len = static_cast<uint32_t>(length);
                break;
            }
            case RM_REF:
                // kept in the registry under its ref until the host releases it or the state closes
                luaL_checktype(L, index, LUA_TFUNCTION);
                lua_pushvalue(L, index);
                value->i = luaL_ref(L, LUA_REGISTRYINDEX);
                break;
            default:
                luaL_error(L, "schema: kind %d cannot be an argument", static_cast<int>(kind));
        }
    }

    // An export's result, strictly: no coercion between strings and numbers, and integers in range
    void to_return(lua_State* L, LuaModInstance* instance, const RmFnDesc& desc, rm_value* value)
    {
        *value = {};
        value->kind = desc.ret;
        int type = lua_type(L, -1);
        bool ok = false;
        switch (desc.ret)
        {
            case RM_BOOL:
                ok = type == LUA_TBOOLEAN;
                value->i = lua_toboolean(L, -1);
                break;
            case RM_I32:
            case RM_U32:
            case RM_I64:
            {
                int isInteger = 0;
                lua_Integer v = type == LUA_TNUMBER ? lua_tointegerx(L, -1, &isInteger) : 0;
                ok = isInteger && (desc.ret == RM_I64
                    || (desc.ret == RM_I32 && v >= INT32_MIN && v <= INT32_MAX)
                    || (desc.ret == RM_U32 && v >= 0 && v <= UINT32_MAX));
                value->i = v;
                break;
            }
            case RM_F64:
                ok = type == LUA_TNUMBER;
                value->f = lua_tonumber(L, -1);
                break;
            case RM_STR:
            {
                ok = type == LUA_TSTRING;
                if (ok)
                {
                    size_t length = 0;
                    const char* text = lua_tolstring(L, -1, &length);
                    instance->string_return.assign(text, length);   // outlives the Lua string, which the pop frees
                    value->p = instance->string_return.data();
                    value->len = static_cast<uint32_t>(length);
                }
                break;
            }
        }

        if (!ok && type == LUA_TNUMBER)
            luaL_error(L, "%s must return %s, got %s", desc.name, kind_name(desc.ret), lua_tostring(L, -1));
        else if (!ok)
            luaL_error(L, "%s must return %s, got %s%s", desc.name, kind_name(desc.ret), type == LUA_TNIL ? "" : "a ", luaL_typename(L, -1));
    }

    int generic_call(lua_State* L)
    {
        auto* instance = static_cast<LuaModInstance*>(lua_touserdata(L, lua_upvalueindex(1)));
        auto* desc = static_cast<RmFnDesc*>(lua_touserdata(L, lua_upvalueindex(2)));

        int given = lua_gettop(L);
        if (given != desc->argc)
            return luaL_error(L, "%s expects %d argument(s), got %d", desc->name, desc->argc, given);

        rm_value args[RmMaxParams];
        for (int i = 0; i < desc->argc; i++)
            to_value(L, i + 1, desc->params[i], &args[i], desc->optional[i]);

        rm_value rets[2] = {};
        rm_value& ret = rets[0];
        rm_error error = {};
        rm_call call = {};
        call.fn = desc->fn;
        call.caller = instance;
        call.argc = desc->argc;
        call.retc = (desc->ret == RM_VOID ? 0 : 1) + (desc->found == RM_VOID ? 0 : 1);
        call.args = args;
        call.rets = rets;
        call.error = &error;

        if (instance->host->invoke(&call) != RM_OK)
        {
            error.message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
            return luaL_error(L, "%s: %s", desc->name, error.message);
        }

        // The try pattern: what was found, or nil
        if (desc->found != RM_VOID)
        {
            if (ret.i == 0) lua_pushnil(L);
            else rm_push_value(L, rets[1]);
            return 1;
        }

        switch (desc->ret)
        {
            case RM_VOID: return 0;
            case RM_BYTES: lua_pushlstring(L, static_cast<const char*>(ret.p), ret.len); return 1;
            case RM_BOOL: lua_pushboolean(L, ret.i != 0); return 1;
            case RM_I32:
            case RM_U32:
            case RM_I64: lua_pushinteger(L, static_cast<lua_Integer>(ret.i)); return 1;
            case RM_F64: lua_pushnumber(L, ret.f); return 1;
            case RM_STR: lua_pushlstring(L, static_cast<const char*>(ret.p), ret.len); return 1;   // copied: valid until the next call only
            default: return luaL_error(L, "%s: the host returned a kind this runtime cannot push", desc->name);
        }
    }

}

void rm_read_desc(lua_State* L, int descIndex, const char* module, const char* name, RmFnDesc* desc)
{
    {
        *desc = {};
        std::snprintf(desc->name, sizeof desc->name, "%s.%s", module, name);

        lua_getfield(L, descIndex, "fn");
        if (!lua_isinteger(L, -1))
            luaL_error(L, "schema: %s has no integer fn", desc->name);
        desc->fn = static_cast<uint64_t>(lua_tointeger(L, -1));   // hex literals above 2^63 wrapped; the bits are the id
        lua_pop(L, 1);

        lua_getfield(L, descIndex, "params");
        luaL_checktype(L, -1, LUA_TTABLE);
        desc->argc = static_cast<int>(luaL_len(L, -1));
        if (desc->argc > RmMaxParams)
            luaL_error(L, "schema: %s takes more than %d parameters", desc->name, RmMaxParams);
        for (int i = 0; i < desc->argc; i++)
        {
            lua_geti(L, -1, i + 1);
            desc->params[i] = kind_of(L, luaL_checkstring(L, -1), false);
            lua_pop(L, 1);
        }
        lua_pop(L, 1);

        lua_getfield(L, descIndex, "ret");
        desc->ret = kind_of(L, luaL_checkstring(L, -1), true);
        lua_pop(L, 1);

        lua_getfield(L, descIndex, "found");
        desc->found = lua_isstring(L, -1) ? kind_of(L, lua_tostring(L, -1), false) : RM_VOID;
        lua_pop(L, 1);

        // record = { at = first, names = { ... } }: those arguments are the members of one table of options
        lua_getfield(L, descIndex, "record");
        if (lua_istable(L, -1))
        {
            lua_getfield(L, -1, "at");
            int first = static_cast<int>(lua_tointeger(L, -1));
            lua_pop(L, 1);
            lua_getfield(L, -1, "names");
            int members = static_cast<int>(luaL_len(L, -1));
            lua_pop(L, 1);
            for (int i = first - 1; i < first - 1 + members && i >= 0 && i < RmMaxParams; i++)
                desc->optional[i] = true;
        }
        lua_pop(L, 1);
    }
}

namespace
{
    // [-1] is one function's descriptor table; pushes the closure that calls it through the host
    void push_function(lua_State* L, LuaModInstance* instance, const char* module, const char* name)
    {
        int descIndex = lua_gettop(L);
        auto* desc = static_cast<RmFnDesc*>(lua_newuserdatauv(L, sizeof(RmFnDesc), 0));
        rm_read_desc(L, descIndex, module, name, desc);

        // stack: ... desc_table, userdata
        lua_pushlightuserdata(L, instance);
        lua_insert(L, -2);
        lua_pushcclosure(L, generic_call, 2);
    }

    // readym.provide(name, table): the table implements the contract the mod declared under that name, so other parts'
    // calls to its functions reach it. Every function the contract declares must be in the table.
    int provide(lua_State* L)
    {
        auto* instance = static_cast<LuaModInstance*>(lua_touserdata(L, lua_upvalueindex(1)));
        const char* contract = luaL_checkstring(L, 1);
        luaL_checktype(L, 2, LUA_TTABLE);

        if (instance->provides_ref != LUA_NOREF)
        {
            lua_rawgeti(L, LUA_REGISTRYINDEX, instance->provides_ref);
            lua_getfield(L, -1, contract);
        }
        else
            lua_pushnil(L);
        if (!lua_isstring(L, -1))
            return luaL_error(L, "readym.provide: %s is not declared with ---@export ---@class %s in this mod's entry file", contract, contract);
        size_t chunkLength = 0;
        const char* chunk = lua_tolstring(L, -1, &chunkLength);

        // The consumer chunk: return { <module> = { <fn> = descriptor, ... } }
        if (luaL_loadbufferx(L, chunk, chunkLength, "=provides", "t") != LUA_OK)
            return lua_error(L);
        lua_call(L, 0, 1);
        lua_pushnil(L);
        if (lua_next(L, -2) == 0)
            return luaL_error(L, "readym.provide: %s declares no module", contract);
        const char* module = lua_tostring(L, -2);
        int functionsIndex = lua_gettop(L);

        std::vector<LuaExport> exports;
        lua_pushnil(L);
        while (lua_next(L, functionsIndex) != 0)
        {
            const char* name = luaL_checkstring(L, -2);
            if (!lua_istable(L, -1))
            {
                lua_pop(L, 1);   // a word about the module, not a function of it
                continue;
            }
            LuaExport entry;
            entry.method = name;
            rm_read_desc(L, lua_gettop(L), module, name, &entry.desc);
            lua_pop(L, 1);

            lua_pushstring(L, name);
            lua_rawget(L, 2);
            if (!lua_isfunction(L, -1))
                return luaL_error(L, "readym.provide: %s declares %s, and the table has no function %s", contract, name, name);
            lua_pop(L, 1);

            if (instance->exports.count(entry.desc.fn) != 0)
                return luaL_error(L, "readym.provide: %s is provided already", contract);
            exports.push_back(entry);
        }

        if (instance->host->provide == nullptr)
            return luaL_error(L, "readym.provide: the host takes no exports");

        std::vector<uint64_t> fns;
        for (const auto& entry : exports)
            fns.push_back(entry.desc.fn);
        rm_error error = {};
        if (instance->host->provide(instance, fns.data(), static_cast<int32_t>(fns.size()), chunk, static_cast<int32_t>(chunkLength), &error) != RM_OK)
        {
            error.message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
            return luaL_error(L, "readym.provide(%s): %s", contract, error.message);
        }

        lua_pushvalue(L, 2);
        int tableRef = luaL_ref(L, LUA_REGISTRYINDEX);   // the table stays reachable while the part lives
        for (auto& entry : exports)
        {
            entry.table_ref = tableRef;
            instance->exports[entry.desc.fn] = entry;
        }

        return 0;
    }

    // Protected: 1 instance, 2 export, 3 call. The function is looked up now, so a mod may replace it after providing.
    int call_export(lua_State* L)
    {
        auto* instance = static_cast<LuaModInstance*>(lua_touserdata(L, 1));
        auto* entry = static_cast<const LuaExport*>(lua_touserdata(L, 2));
        auto* call = static_cast<rm_call*>(lua_touserdata(L, 3));
        lua_settop(L, 0);

        lua_rawgeti(L, LUA_REGISTRYINDEX, entry->table_ref);
        lua_pushlstring(L, entry->method.data(), entry->method.size());
        lua_rawget(L, -2);
        lua_remove(L, -2);
        if (!lua_isfunction(L, -1))
            return luaL_error(L, "%s is no longer a function in the table that was provided", entry->desc.name);

        luaL_checkstack(L, call->argc, "too many arguments");
        for (int i = 0; i < call->argc; i++)
        {
            if (call->args[i].kind != entry->desc.params[i])
                return luaL_error(L, "%s: argument %d is %s, expected %s", entry->desc.name, i + 1, kind_name(call->args[i].kind), kind_name(entry->desc.params[i]));
            rm_push_value(L, call->args[i]);
        }

        bool returns = entry->desc.ret != RM_VOID;
        lua_call(L, call->argc, returns ? 1 : 0);
        if (returns)
        {
            if (call->retc < 1 || call->rets == nullptr)
                return luaL_error(L, "%s returns a value, and the caller has no room for it", entry->desc.name);
            to_return(L, instance, entry->desc, &call->rets[0]);
        }

        return 0;
    }
}

void rm_push_value(lua_State* L, const rm_value& value)
{
    switch (value.kind)
    {
        case RM_BOOL: lua_pushboolean(L, value.i != 0); break;
        case RM_I32:
        case RM_U32:
        case RM_I64: lua_pushinteger(L, static_cast<lua_Integer>(value.i)); break;
        case RM_F64: lua_pushnumber(L, value.f); break;
        case RM_STR:
        case RM_BYTES: lua_pushlstring(L, static_cast<const char*>(value.p), value.len); break;
        default: lua_pushnil(L); break;
    }
}

int32_t rm_call_export(LuaModInstance* instance, rm_call* call)
{
    auto found = instance->exports.find(call->fn);
    if (found == instance->exports.end())
    {
        char message[96];
        std::snprintf(message, sizeof message, "Mod %s exports no function %016llx", instance->id.c_str(), static_cast<unsigned long long>(call->fn));
        rm_set_error(call->error, RM_UNKNOWN_FUNCTION, message);
        return RM_UNKNOWN_FUNCTION;
    }

    const LuaExport& entry = found->second;
    if (call->argc != entry.desc.argc)
    {
        char message[160];
        std::snprintf(message, sizeof message, "%s expects %d argument(s), got %d", entry.desc.name, entry.desc.argc, static_cast<int>(call->argc));
        rm_set_error(call->error, RM_BAD_ARGUMENT, message);
        return RM_BAD_ARGUMENT;
    }

    lua_State* L = instance->L;
    lua_pushcfunction(L, call_export);
    lua_pushlightuserdata(L, instance);
    lua_pushlightuserdata(L, const_cast<LuaExport*>(&entry));
    lua_pushlightuserdata(L, call);
    if (lua_pcall(L, 3, 0, 0) != LUA_OK)
    {
        const char* message = lua_tostring(L, -1);
        rm_set_error(call->error, RM_ERROR, message != nullptr ? message : "(error object is not a string)");
        lua_pop(L, 1);
        return RM_ERROR;
    }

    return RM_OK;
}

void rm_install_schema(lua_State* L, LuaModInstance* instance, const char* schema, size_t length)
{
    if (luaL_loadbufferx(L, schema, length, "=schema", "t") != LUA_OK)
        lua_error(L);
    lua_call(L, 0, 1);
    luaL_checktype(L, -1, LUA_TTABLE);
    int schemaIndex = lua_gettop(L);

    lua_newtable(L);   // readym
    int readymIndex = lua_gettop(L);
    int internalIndex = 0, shapesIndex = 0;

    lua_pushnil(L);
    while (lua_next(L, schemaIndex) != 0)
    {
        // key: module name, value: its functions; __provides holds the contracts this part may provide instead
        const char* module = luaL_checkstring(L, -2);
        luaL_checktype(L, -1, LUA_TTABLE);
        if (std::strcmp(module, "__provides") == 0)
        {
            instance->provides_ref = luaL_ref(L, LUA_REGISTRYINDEX);   // pops the table; the key stays for lua_next
            continue;
        }

        // Never in readym, so no mod's code reaches them: the runtime's own code reads them below
        if (std::strcmp(module, "__internal") == 0 || std::strcmp(module, "__shapes") == 0)
        {
            lua_pop(L, 1);
            continue;
        }

        int functionsIndex = lua_gettop(L);
        lua_newtable(L);
        int moduleIndex = lua_gettop(L);

        lua_pushnil(L);
        while (lua_next(L, functionsIndex) != 0)
        {
            const char* name = luaL_checkstring(L, -2);
            if (!lua_istable(L, -1))
            {
                lua_pop(L, 1);   // a word about the module, such as where a mod's export is reached: the prelude reads it
                continue;
            }
            push_function(L, instance, module, name);   // pushes the closure above the descriptor table
            lua_setfield(L, moduleIndex, name);
            lua_pop(L, 1);   // the descriptor table; the name stays for lua_next
        }

        lua_setfield(L, readymIndex, module);
        lua_pop(L, 1);   // the functions table; the module name stays for lua_next
    }

    lua_pushlightuserdata(L, instance);
    lua_pushcclosure(L, provide, 1);
    lua_setfield(L, readymIndex, "provide");

    lua_getfield(L, schemaIndex, "__internal");
    if (lua_istable(L, -1)) internalIndex = lua_gettop(L);
    lua_getfield(L, schemaIndex, "__shapes");
    if (lua_istable(L, -1)) shapesIndex = lua_gettop(L);
    rm_ecs_install(L, instance->ecs, readymIndex, internalIndex, shapesIndex);
    lua_pop(L, 2);

    // What the kinds alone do not carry, done in Lua around the functions made above
    if (luaL_loadbufferx(L, RmPrelude, std::strlen(RmPrelude), "=readym", "t") != LUA_OK)
        lua_error(L);
    lua_pushvalue(L, readymIndex);
    lua_pushvalue(L, schemaIndex);
    lua_getfield(L, readymIndex, "__entity_of");
    lua_getfield(L, readymIndex, "__entity_id");
    lua_call(L, 4, 0);
    lua_pushnil(L);
    lua_setfield(L, readymIndex, "__entity_of");
    lua_pushnil(L);
    lua_setfield(L, readymIndex, "__entity_id");

    lua_setglobal(L, "readym");
    lua_pop(L, 1);   // the schema
}
