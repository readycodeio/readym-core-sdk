// Builds readym.<module>.<fn> from the schema chunk: one generic C function, one descriptor per exported method.
#include <climits>
#include <cstdint>
#include <cstdio>
#include <cstring>

#include "rm_runtime.h"
#include "lauxlib.h"

namespace
{
    constexpr int MaxParams = 8;

    struct FnDesc
    {
        uint64_t fn;            // the function id the host dispatches on
        int argc;
        uint32_t params[MaxParams];
        uint32_t ret;
        char name[96];          // module.fn, for error messages
    };

    uint32_t kind_of(lua_State* L, const char* text, bool allowVoid)
    {
        if (std::strncmp(text, "fn(", 3) == 0)
            return RM_REF;   // a function of the mod's, which the host calls back through the runtime's call

        static const struct { const char* name; uint32_t kind; } kinds[] = {
            { "bool", RM_BOOL }, { "i32", RM_I32 }, { "u32", RM_U32 }, { "i64", RM_I64 }, { "f64", RM_F64 }, { "str", RM_STR }, { "void", RM_VOID },
        };
        for (const auto& k : kinds)
            if (std::strcmp(text, k.name) == 0 && (allowVoid || k.kind != RM_VOID))
                return k.kind;
        luaL_error(L, "schema: unknown value kind '%s'", text);
        return RM_VOID;
    }

    void to_value(lua_State* L, int index, uint32_t kind, rm_value* value)
    {
        *value = {};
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

    int generic_call(lua_State* L)
    {
        auto* instance = static_cast<LuaModInstance*>(lua_touserdata(L, lua_upvalueindex(1)));
        auto* desc = static_cast<FnDesc*>(lua_touserdata(L, lua_upvalueindex(2)));

        int given = lua_gettop(L);
        if (given != desc->argc)
            return luaL_error(L, "%s expects %d argument(s), got %d", desc->name, desc->argc, given);

        rm_value args[MaxParams];
        for (int i = 0; i < desc->argc; i++)
            to_value(L, i + 1, desc->params[i], &args[i]);

        rm_value ret = {};
        rm_error error = {};
        rm_call call = {};
        call.fn = desc->fn;
        call.caller = instance;
        call.argc = desc->argc;
        call.retc = desc->ret == RM_VOID ? 0 : 1;
        call.args = args;
        call.rets = &ret;
        call.error = &error;

        if (instance->host->invoke(&call) != RM_OK)
        {
            error.message[RM_ERROR_MESSAGE_CAPACITY - 1] = '\0';
            return luaL_error(L, "%s: %s", desc->name, error.message);
        }

        switch (desc->ret)
        {
            case RM_VOID: return 0;
            case RM_BOOL: lua_pushboolean(L, ret.i != 0); return 1;
            case RM_I32:
            case RM_U32:
            case RM_I64: lua_pushinteger(L, static_cast<lua_Integer>(ret.i)); return 1;
            case RM_F64: lua_pushnumber(L, ret.f); return 1;
            case RM_STR: lua_pushlstring(L, static_cast<const char*>(ret.p), ret.len); return 1;   // copied: valid until the next call only
            default: return luaL_error(L, "%s: the host returned a kind this runtime cannot push", desc->name);
        }
    }

    // [-1] is one function's descriptor table: { fn = <integer>, params = { kinds... }, ret = <kind> }
    void push_function(lua_State* L, LuaModInstance* instance, const char* module, const char* name)
    {
        int descIndex = lua_gettop(L);
        auto* desc = static_cast<FnDesc*>(lua_newuserdatauv(L, sizeof(FnDesc), 0));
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
        if (desc->argc > MaxParams)
            luaL_error(L, "schema: %s takes more than %d parameters", desc->name, MaxParams);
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

        // stack: ... desc_table, userdata
        lua_pushlightuserdata(L, instance);
        lua_insert(L, -2);
        lua_pushcclosure(L, generic_call, 2);
    }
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

    lua_pushnil(L);
    while (lua_next(L, schemaIndex) != 0)
    {
        // key: module name, value: its functions
        const char* module = luaL_checkstring(L, -2);
        luaL_checktype(L, -1, LUA_TTABLE);
        int functionsIndex = lua_gettop(L);
        lua_newtable(L);
        int moduleIndex = lua_gettop(L);

        lua_pushnil(L);
        while (lua_next(L, functionsIndex) != 0)
        {
            const char* name = luaL_checkstring(L, -2);
            luaL_checktype(L, -1, LUA_TTABLE);
            push_function(L, instance, module, name);   // pushes the closure above the descriptor table
            lua_setfield(L, moduleIndex, name);
            lua_pop(L, 1);   // the descriptor table; the name stays for lua_next
        }

        lua_setfield(L, readymIndex, module);
        lua_pop(L, 1);   // the functions table; the module name stays for lua_next
    }

    lua_setglobal(L, "readym");
    lua_pop(L, 1);   // the schema
}
