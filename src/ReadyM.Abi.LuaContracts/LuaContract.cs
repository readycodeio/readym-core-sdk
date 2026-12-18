using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// A contract a Lua mod declares with ---@export on a ---@class: TestMod2.Counter is called from C# as
/// TestMod2.ICounter and from Lua as readym.counter.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record LuaContract(string Name, string Namespace, string Interface, string Module, IReadOnlyList<LuaContractMethod> Methods, int Line);

/// <summary>One function of the contract's table: its Lua and C# names, id, parameters, return kind and doc lines.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record LuaContractMethod(string LuaName, string Name, ulong Fn, IReadOnlyList<LuaContractParam> Params, string Ret, IReadOnlyList<string> Doc, int Line);

/// <summary>A parameter: its C# name and its value kind as the schema spells it (bool, i32, u32, i64, f64, str).</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record LuaContractParam(string Name, string Kind);

/// <summary>Why a declaration cannot be a contract, at a 1-based line of the file.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record LuaContractError(int Line, string Message);

/// <summary>A file's contracts, and its errors; a contract with an error is left out.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record LuaContractSet(IReadOnlyList<LuaContract> Contracts, IReadOnlyList<LuaContractError> Errors);
