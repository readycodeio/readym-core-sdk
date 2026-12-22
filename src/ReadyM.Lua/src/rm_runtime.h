// Shared between the runtime and the marshaller: one mod part's state.
#pragma once

#include <cstdint>
#include <string>
#include <unordered_map>

#include "rm_abi.h"
#include "lua.h"
#include "lauxlib.h"

constexpr int RmMaxParams = 8;

// One function of a schema: what the host dispatches on and how its values are marshalled
struct RmFnDesc
{
    uint64_t fn;
    int argc;
    uint32_t params[RmMaxParams];
    uint32_t ret;
    uint32_t found;         // what a try pattern finds, the second result; RM_VOID when the function is none
    bool optional[RmMaxParams];   // a member of a record of options: nil is sent as nothing
    char name[96];          // module.fn, for error messages
};

// A function this part provides, by function id: the table readym.provide was given and the function's name in it
struct LuaExport
{
    int table_ref = LUA_NOREF;
    std::string method;
    RmFnDesc desc{};
};

struct LuaModInstance
{
    lua_State* L = nullptr;           // owned; closed in destroy
    const rm_host_api* host = nullptr; // borrowed, process lifetime
    int mod_ref = LUA_NOREF;          // registry ref to the table the entry file returned
    int provides_ref = LUA_NOREF;     // registry ref to the schema's __provides: contract name -> its consumer chunk
    struct RmEcs* ecs = nullptr;      // owned: readym.shapes and readym.entities, over the schema's __internal and __shapes
    int call_depth = 0;               // host calls into the mod now running; at the outermost return, open queries close
    std::unordered_map<uint64_t, LuaExport> exports;
    std::string string_return;        // an export's string return, valid until the next one this part makes
    std::string id;
};

// Builds the readym global from the schema chunk: readym.<module>.<fn>, each a closure over one generic call, and
// readym.provide over the schema's __provides. Raises a Lua error on a malformed schema, so call it protected.
void rm_install_schema(lua_State* L, LuaModInstance* instance, const char* schema, size_t length);

// Runs one of the part's exports for another part's call; never raises.
int32_t rm_call_export(LuaModInstance* instance, rm_call* call);

// Reads one function's descriptor table at descIndex: { fn = <integer>, params = { kinds... }, ret = <kind> }.
void rm_read_desc(lua_State* L, int descIndex, const char* module, const char* name, RmFnDesc* desc);

// Pushes a value the host passed in, as its Lua counterpart.
void rm_push_value(lua_State* L, const rm_value& value);

// Copies a message into an rm_error, cut on a UTF-8 boundary and terminated.
void rm_set_error(rm_error* error, int32_t code, const char* message);
