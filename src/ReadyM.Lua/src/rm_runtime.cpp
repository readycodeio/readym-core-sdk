// The Lua language runtime: one sandboxed lua_State per mod part, behind the three runtime entries.
#include <algorithm>
#include <cstring>
#include <fstream>
#include <iterator>
#include <string>
#include <new>

#include "rm_runtime.h"
#include "rm_ecs.h"
#include "lauxlib.h"
#include "lualib.h"

#if defined(_WIN32)
#define RM_EXPORT extern "C" __declspec(dllexport)
#else
#define RM_EXPORT extern "C" __attribute__((visibility("default")))
#endif

void rm_set_error(rm_error* error, int32_t code, const char* message)
{
    if (error == nullptr)
        return;

    error->code = code;
    size_t length = message != nullptr ? std::strlen(message) : 0;
    if (length >= RM_ERROR_MESSAGE_CAPACITY)
    {
        length = RM_ERROR_MESSAGE_CAPACITY - 1;
        // back off continuation bytes, then the lead byte of the sequence the cut split
        while (length > 0 && (static_cast<unsigned char>(message[length]) & 0xC0) == 0x80)
            length--;
    }

    if (length > 0)
        std::memcpy(error->message, message, length);
    error->message[length] = '\0';
}

namespace
{
    // load, text chunks only: a binary chunk can crash the VM, so mods never load one
    int safe_load(lua_State* L)
    {
        size_t length = 0;
        const char* chunk = luaL_checklstring(L, 1, &length);
        const char* name = luaL_optstring(L, 2, chunk);
        if (luaL_loadbufferx(L, chunk, length, name, "t") != LUA_OK)
        {
            luaL_pushfail(L);
            lua_insert(L, -2);
            return 2;
        }

        if (!lua_isnone(L, 4))
        {
            // the env argument becomes the chunk's first upvalue, as the standard load does
            lua_pushvalue(L, 4);
            if (!lua_setupvalue(L, -2, 1))
                lua_pop(L, 1);
        }

        return 1;
    }

    void open_sandboxed_libs(lua_State* L)
    {
        static const luaL_Reg libs[] = {
            { LUA_GNAME, luaopen_base },
            { LUA_TABLIBNAME, luaopen_table },
            { LUA_STRLIBNAME, luaopen_string },
            { LUA_MATHLIBNAME, luaopen_math },
            { LUA_UTF8LIBNAME, luaopen_utf8 },
            { LUA_COLIBNAME, luaopen_coroutine },
        };
        for (const auto& lib : libs)
        {
            luaL_requiref(L, lib.name, lib.func, 1);
            lua_pop(L, 1);
        }

        for (const char* name : { "dofile", "loadfile" })
        {
            lua_pushnil(L);
            lua_setglobal(L, name);
        }

        lua_pushcfunction(L, safe_load);
        lua_setglobal(L, "load");

        lua_getglobal(L, LUA_STRLIBNAME);
        lua_pushnil(L);
        lua_setfield(L, -2, "dump");
        lua_pop(L, 1);
    }

    // "<mod id>/<entry relative to the mod's root>": Lua cuts long chunk names in messages, and a modder knows this one
    std::string chunk_name(const LuaModInstance* instance, const rm_mod_info* info)
    {
        std::string entry = info->entry;
        std::string root = info->root != nullptr ? info->root : "";
        while (!root.empty() && (root.back() == '/' || root.back() == '\\'))
            root.pop_back();

        std::string relative = !root.empty() && entry.size() > root.size() + 1 && entry.compare(0, root.size(), root) == 0
            ? entry.substr(root.size() + 1)
            : entry;
        std::replace(relative.begin(), relative.end(), '\\', '/');
        return instance->id + "/" + relative;
    }

    // Protected: libraries, schema, then the entry file, which must return the mod's table
    int setup(lua_State* L)
    {
        auto* instance = static_cast<LuaModInstance*>(lua_touserdata(L, 1));
        auto* info = static_cast<const rm_mod_info*>(lua_touserdata(L, 2));
        lua_settop(L, 0);

        open_sandboxed_libs(L);
        rm_install_schema(L, instance, info->schema, static_cast<size_t>(info->schema_len));

        // print writes to the relay's log through log.info, when the host exports one
        static const char print_chunk[] =
            "local log = readym and readym.log\n"
            "if log and log.info then\n"
            "  print = function(...)\n"
            "    local parts = {}\n"
            "    for i = 1, select('#', ...) do parts[i] = tostring((select(i, ...))) end\n"
            "    log.info(table.concat(parts, '\\t'))\n"
            "  end\n"
            "end\n";
        if (luaL_loadbufferx(L, print_chunk, sizeof print_chunk - 1, "=print", "t") != LUA_OK)
            return lua_error(L);
        lua_call(L, 0, 0);

        std::ifstream file(info->entry, std::ios::binary);
        if (!file)
            return luaL_error(L, "Cannot open %s", info->entry);
        std::string text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        size_t start = text.compare(0, 3, "\xEF\xBB\xBF") == 0 ? 3 : 0;   // a UTF-8 BOM, as the standard loader skips it

        std::string name = chunk_name(instance, info);
        if (luaL_loadbufferx(L, text.data() + start, text.size() - start, ("@" + name).c_str(), "t") != LUA_OK)
            return lua_error(L);
        lua_call(L, 0, 1);
        if (!lua_istable(L, -1))
            return luaL_error(L, "%s must return a table of the mod's functions, returned %s", name.c_str(), luaL_typename(L, -1));

        instance->mod_ref = luaL_ref(L, LUA_REGISTRYINDEX);
        return 0;
    }

    void* rt_create(const rm_host_api* host, const rm_mod_info* info, rm_error* error)
    {
        if (host == nullptr || host->abi_version != RM_ABI_VERSION)
        {
            rm_set_error(error, RM_ERROR, "The host speaks another ABI version");
            return nullptr;
        }

        if (info == nullptr || info->entry == nullptr)
        {
            rm_set_error(error, RM_NO_ENTRY, "No Lua entry file");
            return nullptr;
        }

        auto* instance = new (std::nothrow) LuaModInstance();
        lua_State* L = instance != nullptr ? luaL_newstate() : nullptr;
        if (L == nullptr)
        {
            delete instance;
            rm_set_error(error, RM_ERROR, "Out of memory creating a Lua state");
            return nullptr;
        }

        instance->L = L;
        instance->host = host;
        instance->ecs = rm_ecs_new(instance);
        instance->id = info->id != nullptr ? info->id : "";

        lua_pushcfunction(L, setup);
        lua_pushlightuserdata(L, instance);
        lua_pushlightuserdata(L, const_cast<rm_mod_info*>(info));
        if (lua_pcall(L, 2, 0, 0) != LUA_OK)
        {
            rm_set_error(error, RM_ERROR, lua_tostring(L, -1));
            lua_close(L);
            rm_ecs_delete(instance->ecs);
            delete instance;
            return nullptr;
        }

        rm_ecs_close_queries(L, instance->ecs);   // a query the entry file left open
        return instance;
    }

    int32_t phase_body(void* handle, rm_phase phase, rm_error* error)
    {
        auto* instance = static_cast<LuaModInstance*>(handle);
        const char* name = phase == RM_PHASE_START ? "start" : phase == RM_PHASE_UPDATE ? "update" : nullptr;
        if (name == nullptr)
        {
            rm_set_error(error, RM_BAD_ARGUMENT, "Unknown phase");
            return RM_BAD_ARGUMENT;
        }

        lua_State* L = instance->L;
        lua_rawgeti(L, LUA_REGISTRYINDEX, instance->mod_ref);
        lua_pushstring(L, name);
        lua_rawget(L, -2);   // raw: a metatable on the mod's table never runs outside a protected call
        if (!lua_isfunction(L, -1))
        {
            lua_pop(L, 2);
            return RM_OK;
        }

        if (lua_pcall(L, 0, 0, 0) != LUA_OK)
        {
            const char* message = lua_tostring(L, -1);
            rm_set_error(error, RM_ERROR, message != nullptr ? message : "(error object is not a string)");
            lua_pop(L, 2);
            return RM_ERROR;
        }

        lua_pop(L, 1);
        return RM_OK;
    }

    int32_t call_body(void* handle, int64_t ref, rm_call* call)
    {
        auto* instance = static_cast<LuaModInstance*>(handle);
        if (call->fn != 0)
            return rm_call_export(instance, call);

        lua_State* L = instance->L;
        lua_rawgeti(L, LUA_REGISTRYINDEX, static_cast<lua_Integer>(ref));
        if (!lua_isfunction(L, -1))
        {
            lua_pop(L, 1);
            rm_set_error(call->error, RM_BAD_ARGUMENT, "No function is registered under that ref: it was released");
            return RM_BAD_ARGUMENT;
        }

        if (!lua_checkstack(L, call->argc))
        {
            lua_pop(L, 1);
            rm_set_error(call->error, RM_ERROR, "Too many arguments for the Lua stack");
            return RM_ERROR;
        }

        for (int i = 0; i < call->argc; i++)
            rm_push_value(L, call->args[i]);

        if (lua_pcall(L, call->argc, 0, 0) != LUA_OK)
        {
            const char* message = lua_tostring(L, -1);
            rm_set_error(call->error, RM_ERROR, message != nullptr ? message : "(error object is not a string)");
            lua_pop(L, 1);
            return RM_ERROR;
        }

        return RM_OK;
    }

    // A host call into the mod. When the outermost one returns, a query a loop left by break or by an error is closed:
    // its views raise from then on, instead of reading memory the world may have moved.
    struct HostCall
    {
        LuaModInstance* instance;
        explicit HostCall(void* handle) : instance(static_cast<LuaModInstance*>(handle)) { instance->call_depth++; }
        ~HostCall()
        {
            if (--instance->call_depth == 0)
                rm_ecs_close_queries(instance->L, instance->ecs);
        }
    };

    int32_t rt_phase(void* handle, rm_phase phase, rm_error* error)
    {
        HostCall scope(handle);
        return phase_body(handle, phase, error);
    }

    int32_t rt_call(void* handle, int64_t ref, rm_call* call)
    {
        HostCall scope(handle);
        return call_body(handle, ref, call);
    }

    void rt_release(void* handle, int64_t ref)
    {
        auto* instance = static_cast<LuaModInstance*>(handle);
        luaL_unref(instance->L, LUA_REGISTRYINDEX, static_cast<int>(ref));
    }

    void rt_destroy(void* handle)
    {
        auto* instance = static_cast<LuaModInstance*>(handle);
        if (instance == nullptr)
            return;
        lua_close(instance->L);   // collects every query and shape, which still reach into the binding
        rm_ecs_delete(instance->ecs);
        delete instance;
    }

    const rm_runtime_api g_api = { RM_ABI_VERSION, sizeof(rm_runtime_api), rt_create, rt_phase, rt_destroy, rt_call, rt_release };
}

RM_EXPORT int32_t rm_get_runtime_api(const rm_runtime_api** out)
{
    if (out == nullptr)
        return RM_BAD_ARGUMENT;
    *out = &g_api;
    return RM_OK;
}
