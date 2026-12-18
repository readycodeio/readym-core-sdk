// Shared between the runtime and the marshaller: one mod part's state.
#pragma once

#include <string>

#include "rm_abi.h"
#include "lua.h"
#include "lauxlib.h"

struct LuaModInstance
{
    lua_State* L = nullptr;           // owned; closed in destroy
    const rm_host_api* host = nullptr; // borrowed, process lifetime
    int mod_ref = LUA_NOREF;          // registry ref to the table the entry file returned
    std::string id;
};

// Builds the readym global from the schema chunk: readym.<module>.<fn>, each a closure over one generic call.
// Raises a Lua error on a malformed schema, so call it protected.
void rm_install_schema(lua_State* L, LuaModInstance* instance, const char* schema, size_t length);

// Copies a message into an rm_error, cut on a UTF-8 boundary and terminated.
void rm_set_error(rm_error* error, int32_t code, const char* message);
