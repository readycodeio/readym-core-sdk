using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ReadyM.Abi.LuaContracts;

/// <summary>Lua contracts as schema chunks, in the format SdkSchema.Lua uses.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class LuaContractSchema
{
    /// <summary>The schema key under which a providing Lua part finds the contracts it may provide.</summary>
    public const string ProvidesKey = "__provides";

    /// <summary>What a caller's Lua part binds: return { counter = { add = { fn = ..., params = { "i32" }, ret = "i32" } } }.</summary>
    public static string Consumer(LuaContract contract)
    {
        var lua = new StringBuilder();
        lua.Append("return {\n");
        lua.Append($"  {contract.Module} = {{\n");
        lua.Append($"    __path = \"{contract.Name}\",\n");   // reached as readym.exports.<its dotted name>
        foreach (var method in contract.Methods)
        {
            var parameters = string.Join(", ", method.Params.Select(p => $"\"{p.Kind}\""));
            lua.Append($"    {method.LuaName} = {{ fn = 0x{method.Fn:x16}, params = {{ {parameters} }}, ret = \"{method.Ret}\" }},\n");
        }

        lua.Append("  },\n}");
        return lua.ToString();
    }

    /// <summary>
    /// What the providing Lua part gets beside its own bindings: each contract's consumer chunk by contract name, which
    /// readym.provide reads its functions from and hands the host.
    /// </summary>
    public static string Provides(IEnumerable<LuaContract> contracts)
    {
        var lua = new StringBuilder();
        lua.Append($"return {{\n  {ProvidesKey} = {{\n");
        foreach (var contract in contracts)
            lua.Append($"    [\"{contract.Name}\"] = [==[{Consumer(contract)}]==],\n");
        lua.Append("  },\n}");
        return lua.ToString();
    }
}
