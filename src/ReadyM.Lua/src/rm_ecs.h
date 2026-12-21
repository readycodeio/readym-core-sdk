// The ECS binding's entry points: readym.shapes and readym.entities over the host's internal exports.
#pragma once

#include "rm_runtime.h"

struct RmEcs;

RmEcs* rm_ecs_new(LuaModInstance* instance);
void rm_ecs_delete(RmEcs* ecs);

// Builds readym.shapes and readym.entities into the table at readymIndex, from the schema's __internal and __shapes
// tables (0 when the schema has none). Raises on a malformed schema, so call it protected.
void rm_ecs_install(lua_State* L, RmEcs* ecs, int readymIndex, int internalIndex, int shapesIndex);

// Ends every query a loop left open: their views raise from here on. Called when a host call into the mod returns.
void rm_ecs_close_queries(lua_State* L, RmEcs* ecs);
