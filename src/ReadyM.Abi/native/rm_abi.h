/* The host ABI as C sees it. Mirrors ReadyM.Abi's C# structs field for field; the asserts below pin every layout. */
#ifndef RM_ABI_H
#define RM_ABI_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define RM_ABI_VERSION 3

/* Status codes (RmStatus) */
#define RM_OK 0
#define RM_ERROR 1
#define RM_UNKNOWN_FUNCTION 2
#define RM_BAD_ARGUMENT 3
#define RM_NO_ENTRY 4

/* Value kinds (RmValueKind) */
#define RM_VOID 0u
#define RM_BOOL 1u
#define RM_I32 2u
#define RM_U32 3u
#define RM_I64 4u
#define RM_F64 5u
#define RM_STR 6u
#define RM_REF 7u   /* a function of the sending runtime's, by its id: i */
#define RM_BYTES 8u /* a struct's bytes: p, len; borrowed for the call */

/* Phases (RmPhase) */
#define RM_PHASE_START 1
#define RM_PHASE_UPDATE 2

#define RM_ERROR_MESSAGE_CAPACITY 256

typedef struct rm_value
{
    uint32_t kind;
    uint32_t len;       /* bytes, for RM_STR */
    int64_t i;          /* bool, integers */
    double f;           /* RM_F64 */
    const void* p;      /* RM_STR: UTF-8, borrowed for the call */
} rm_value;

typedef struct rm_error
{
    int32_t code;
    char message[RM_ERROR_MESSAGE_CAPACITY];   /* NUL-terminated UTF-8 */
} rm_error;

/* What a write of one field is, as the host says it. Applied to the row of the field's component and the row of its
   times: when the stored value differs from the new one by test, store it and set bit in the dirty mask, and in the API
   mask when api_offset is not -1; then, changed or not, copy *clock to the field's time when time_component is not -1. */
#define RM_TEST_EXACT 0
#define RM_TEST_SCALAR 1   /* a float or a double within tolerance; a change from or to zero always counts */
#define RM_TEST_VECTOR 2   /* floats: the squared distance within tolerance, and so does any member from or to zero */

typedef struct rm_write_recipe
{
    int32_t value_offset;
    uint8_t value_size;
    uint8_t test;
    uint8_t mask_size;       /* 1, 2, 4 or 8; 0 when the component has no masks */
    uint8_t bit;
    float tolerance;
    int32_t dirty_offset;
    int32_t api_offset;
    int32_t time_component;
    int32_t time_offset;
    int64_t clock;           /* the address of the host's current network time, a uint32_t */
} rm_write_recipe;

typedef struct rm_call
{
    uint64_t fn;
    void* caller;
    int32_t argc;
    int32_t retc;
    rm_value* args;
    rm_value* rets;
    rm_error* error;
} rm_call;

typedef struct rm_host_api
{
    uint32_t abi_version;
    uint32_t size;
    int32_t (*invoke)(rm_call* call);
    /* the caller's mod exports these function ids, described by the schema chunk; calls to them reach its runtime's call */
    int32_t (*provide)(void* caller, const uint64_t* fns, int32_t count, const char* schema, int32_t schema_len, rm_error* error);
} rm_host_api;

typedef struct rm_mod_info
{
    const char* id;
    const char* root;
    const char* entry;
    const char* schema;
    int32_t schema_len;
} rm_mod_info;

typedef int32_t rm_phase;

typedef struct rm_runtime_api
{
    uint32_t abi_version;
    uint32_t size;
    void* (*create)(const rm_host_api* host, const rm_mod_info* info, rm_error* error);
    int32_t (*phase)(void* instance, rm_phase phase, rm_error* error);
    void (*destroy)(void* instance);
    /* runs a function the instance handed out as a ref (call->fn 0), or one of its exports (call->fn set) */
    int32_t (*call)(void* instance, int64_t ref, rm_call* call);
    /* the host no longer holds the ref */
    void (*release)(void* instance, int64_t ref);
} rm_runtime_api;

#ifdef __cplusplus
}
#define RM_STATIC_ASSERT(cond, msg) static_assert(cond, msg)
#else
#define RM_STATIC_ASSERT(cond, msg) _Static_assert(cond, msg)
#endif

/* 64-bit layouts; the C# side asserts the same numbers in its tests */
RM_STATIC_ASSERT(sizeof(void*) == 8, "the host ABI is 64-bit only");
RM_STATIC_ASSERT(sizeof(rm_value) == 32 && offsetof(rm_value, i) == 8 && offsetof(rm_value, f) == 16 && offsetof(rm_value, p) == 24, "rm_value layout");
RM_STATIC_ASSERT(sizeof(rm_error) == 260 && offsetof(rm_error, message) == 4, "rm_error layout");
RM_STATIC_ASSERT(sizeof(rm_call) == 48 && offsetof(rm_call, caller) == 8 && offsetof(rm_call, argc) == 16 && offsetof(rm_call, args) == 24 && offsetof(rm_call, error) == 40, "rm_call layout");
RM_STATIC_ASSERT(sizeof(rm_host_api) == 24 && offsetof(rm_host_api, invoke) == 8 && offsetof(rm_host_api, provide) == 16, "rm_host_api layout");
RM_STATIC_ASSERT(sizeof(rm_mod_info) == 40 && offsetof(rm_mod_info, schema_len) == 32, "rm_mod_info layout");
RM_STATIC_ASSERT(sizeof(rm_runtime_api) == 48 && offsetof(rm_runtime_api, create) == 8 && offsetof(rm_runtime_api, destroy) == 24 && offsetof(rm_runtime_api, call) == 32 && offsetof(rm_runtime_api, release) == 40, "rm_runtime_api layout");

#endif
