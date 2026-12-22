using System.Text;
using ReadyM.Abi.LuaContracts;

namespace ReadyM.Abi.Generators.Tests;

// What a Lua file declares for others to call: the contracts read from its annotations, their ids, the errors that keep
// a declaration from being one, and the schema chunks the relay hands Lua parts.
public sealed class LuaContractParserTests
{
    private const string Counter = """
        -- an ordinary comment
        ---@class Helper
        local helper = {}

        ---@export
        ---@class TestMod2.Counter
        local counter = {}

        ---Adds to the count
        ---and returns the new total.
        ---@param amount i32 how much
        ---@return i32 total
        function counter.add(amount) return amount end

        ---@param name string
        ---@param loud boolean
        ---@param times integer
        ---@param scale number
        ---@param player u32
        ---@return string
        function counter.describe_all(name, loud, times, scale, player) return name end

        function counter.reset() end

        function counter._private(x) return x end

        function helper.unrelated(x) return x end

        return {}
        """;

    // FNV-1a 64, as the parser computes function ids
    private static ulong Fnv(string text)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 0x100000001b3UL;
        }

        return hash;
    }

    [Fact]
    public void An_exported_class_becomes_a_contract_with_its_functions_kinds_docs_and_ids()
    {
        var set = LuaContractParser.Parse(Counter);

        Assert.Empty(set.Errors);
        var contract = Assert.Single(set.Contracts);
        Assert.Equal(("TestMod2.Counter", "TestMod2", "ICounter", "counter", 6), (contract.Name, contract.Namespace, contract.Interface, contract.Module, contract.Line));
        Assert.Equal(["add", "describe_all", "reset"], contract.Methods.Select(m => m.LuaName));
        Assert.Equal(["Add", "DescribeAll", "Reset"], contract.Methods.Select(m => m.Name));

        var add = contract.Methods[0];
        Assert.Equal([new LuaContractParam("amount", "i32")], add.Params);
        Assert.Equal("i32", add.Ret);
        Assert.Equal(["Adds to the count", "and returns the new total."], add.Doc);
        Assert.Equal(Fnv("TestMod2.Counter.add(i32)"), add.Fn);

        var describe = contract.Methods[1];
        Assert.Equal(["str", "bool", "i64", "f64", "u32"], describe.Params.Select(p => p.Kind));
        Assert.Equal("str", describe.Ret);
        Assert.Equal(Fnv("TestMod2.Counter.describe_all(str,bool,i64,f64,u32)"), describe.Fn);

        Assert.Equal(("void", 0), (contract.Methods[2].Ret, contract.Methods[2].Params.Count));
    }

    [Fact]
    public void Each_declaration_that_cannot_be_a_contract_is_an_error_at_its_line_and_the_contract_is_left_out()
    {
        var set = LuaContractParser.Parse("""
            ---@export
            local stray = {}

            ---@export
            ---@class Undotted
            local undotted = {}

            ---@export
            ---@class Mod.NoTable
            print("not a table")

            ---@export
            ---@class Mod.Bad
            local bad = {}

            function bad:with_self() end

            ---@param a string
            function bad.unannotated(a, b) end

            ---@param x fun(p: integer)
            function bad.takes_fn(x) end

            ---@param x integer?
            function bad.optional(x) end

            ---@param x string|integer
            function bad.union(x) end

            ---@param x table
            function bad.table(x) end

            ---@param ghost string
            function bad.extra() end

            ---@return integer
            ---@return integer
            function bad.two() end

            function bad.varargs(...) end

            ---@export
            ---@class Mod.Clash
            local clash = {}
            function clash.same_name() end
            function clash.SameName() end

            ---@export
            ---@class Mod.Good
            local good = {}
            function good.ping() end
            """);

        Assert.Equal(
            [
                "1: ---@export goes on a ---@class, in the same annotation block",
                "5: Contract Undotted needs a dotted name, such as <Mod>.Undotted, so contracts of different mods never clash",
                "9: Contract Mod.NoTable must be followed by the table that implements it, such as local no_table = {}",
                "16: Mod.Bad.with_self: declare it as bad.with_self: an export is called without self",
                "19: Mod.Bad.unannotated: parameter b has no ---@param b <type>",
                "21: Mod.Bad.takes_fn: parameter x is a function, which a Lua export cannot take or return yet",
                "24: Mod.Bad.optional: parameter x is integer?: an export's values are never nil and have one type; use boolean, integer, number or string, or i32, u32, i64 or f64",
                "27: Mod.Bad.union: parameter x is string|integer: an export's values are never nil and have one type; use boolean, integer, number or string, or i32, u32, i64 or f64",
                "30: Mod.Bad.table: parameter x is table, which the host ABI cannot carry: use boolean, integer, number or string, or i32, u32, i64 or f64",
                "33: Mod.Bad.extra: ---@param ghost names no parameter of the function",
                "37: Mod.Bad.two: returns one value at most",
                "40: Mod.Bad.varargs: takes ..., and an export takes a fixed list of parameters",
                "46: Mod.Clash.SameName: is SameName in C#, as same_name is: rename one",
            ],
            set.Errors.Select(e => $"{e.Line}: {e.Message}"));
        Assert.Equal(["Mod.Good"], set.Contracts.Select(c => c.Name));
    }

    [Fact]
    public void The_consumer_chunk_binds_the_module_and_the_provides_chunk_carries_it_by_contract_name()
    {
        var contract = LuaContractParser.Parse(Counter).Contracts.Single();
        var add = Fnv("TestMod2.Counter.add(i32)");

        var consumer = LuaContractSchema.Consumer(contract);
        var provides = LuaContractSchema.Provides([contract]);

        Assert.StartsWith($"return {{\n  counter = {{\n    __path = \"TestMod2.Counter\",\n    add = {{ fn = 0x{add:x16}, params = {{ \"i32\" }}, ret = \"i32\" }},\n", consumer);
        Assert.Contains("    reset = { fn = 0x", consumer);
        Assert.Equal($"return {{\n  __provides = {{\n    [\"TestMod2.Counter\"] = [==[{consumer}]==],\n  }},\n}}", provides);
    }
}
