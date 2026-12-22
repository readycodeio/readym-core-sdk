using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using ReadyM.Abi;
using ReadyM.Abi.LuaContracts;
using ReadyM.Abi.Generators;
using ReadyM.Abi.Runtime.CoreClr;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

// One mod calling another's export: a C# mod declaring and providing it, a C# mod calling it through the copy the
// generator makes from an aliased reference, a Lua mod calling it, and the provider's destruction leaving a clean error
// behind; and a Lua mod providing what its annotations declare.
[Collection(nameof(FakeHost))]
public sealed unsafe class ExportsTests : IDisposable
{
    private readonly FakeHost _host = new();
    private readonly RmRuntimeApi* _cs = (RmRuntimeApi*)CoreClrRuntime.GetRuntimeApi();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-export-tests", Guid.NewGuid().ToString("N"));

    public ExportsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { /* a loaded assembly can hold its file for a moment */ }
    }

    private static IEnumerable<MetadataReference> Platform() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(IAbiMod).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(RmStatus).Assembly.Location));

    private sealed class LuaFile(string path) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(File.ReadAllText(path));
    }

    /// <summary>A mod compiled with the generator, reading the given Lua files and calling the given mods (aliased, never copied).</summary>
    private static string Emit(string folder, string name, string source, string[]? lua = null, string[]? calls = null)
    {
        Directory.CreateDirectory(folder);
        Compilation compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)],
            Platform().Concat((calls ?? []).Select(r => MetadataReference.CreateFromFile(r).WithAliases([Path.GetFileNameWithoutExtension(r).Replace(".", "_")]))),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        CSharpGeneratorDriver.Create([new SdkExportGenerator().AsSourceGenerator()], additionalTexts: [.. (lua ?? []).Select(p => new LuaFile(p))])
            .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out _);

        var path = Path.Combine(folder, name + ".dll");
        var result = compilation.Emit(path);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return path;
    }

    [Fact]
    public void An_export_carries_a_struct_an_enum_a_try_a_record_and_an_event_to_C_sharp_and_to_Lua()
    {
        var providerFolder = Path.Combine(_root, "Kinds");
        var providerDll = Emit(providerFolder, "Test.Kinds", """
            using System;
            using ReadyM.Abi;
            using ReadyM.Abi.Server;
            using Kinds;
            namespace Kinds
            {
                public enum Mood { Calm = 1, Angry = 2 }
                // A STRUCT OF THE MOD'S OWN goes into its schema by being named in an export: every field is something the schema can say
                public record struct Offer(int Price, float Weight);
                public struct Crate { public Offer Best; public InlineString64 Label; public bool Sealed; public Mood Mood; }
                public sealed record Order { public string? Label { get; init; } public int Count { get; init; } = 3; public bool Rush { get; init; } }
                [SdkExport] public interface IShop
                {
                    ushort Next(ushort after);                          // a small number crosses as its bytes
                    InlineString64 Shout(InlineString64 text);          // text lying inline, as its 64 bytes
                    Guid Echo(Guid id);
                    Mood Flip(Mood mood);
                    bool TryPrice(string item, out int price);           // found or not, and the value
                    bool TryName(int id, out string name);
                    string Place(Order order);                           // a record of options: its members
                    event Action<string, Mood>? OnSold;                  // a subscription
                    void Sell(string item);
                    Offer Better(Offer than);
                    Crate Seal(Crate crate);
                }
            }
            public sealed class Shop : IAbiMod, IShop
            {
                public void Start() { }
                public void Update() { }
                public ushort Next(ushort after) => (ushort)(after + 1);
                public InlineString64 Shout(InlineString64 text) => text.ToString().ToUpperInvariant();
                public Guid Echo(Guid id) => id;
                public Mood Flip(Mood mood) => mood == Mood.Calm ? Mood.Angry : Mood.Calm;
                public bool TryPrice(string item, out int price) { price = item == "bread" ? 4 : 0; return item == "bread"; }
                public bool TryName(int id, out string name) { name = id == 1 ? "bread" : ""; return id == 1; }
                public string Place(Order order) => $"{order.Label ?? "(no label)"} x{order.Count} rush {order.Rush}";
                public event Action<string, Mood>? OnSold;
                public void Sell(string item) => OnSold?.Invoke(item, Mood.Angry);
                public Offer Better(Offer than) => than with { Price = than.Price - 1 };
                public Crate Seal(Crate crate) { crate.Sealed = true; crate.Best = Better(crate.Best); return crate; }
            }
            """);
        var buyerFolder = Path.Combine(_root, "Buyer");
        Emit(buyerFolder, "Test.Buyer", """
            using System;
            using ReadyM.Abi.Server;
            using Kinds;
            public sealed class Buyer(ILog log, IShop shop) : IAbiMod
            {
                public void Start()
                {
                    var id = new Guid("01234567-89ab-cdef-0123-456789abcdef");
                    log.Info($"{shop.Next(41)} {shop.Shout("hey")} {shop.Echo(id) == id} {shop.Flip(Mood.Calm)}");
                    log.Info($"{shop.TryPrice("bread", out var price)} {price} {shop.TryPrice("gold", out var none)} {none} {shop.TryName(1, out var name)} {name}");
                    log.Info(shop.Place(new Order { Label = "crate", Rush = true }) + "; " + shop.Place(new Order { Count = 9 }));

                    Action<string, Mood> heard = (item, mood) => log.Info($"C# heard {item} {mood}");
                    shop.OnSold += heard;
                    shop.Sell("bread");
                    shop.OnSold -= heard;
                    shop.Sell("unheard");

                    // The other mod's struct, as a type this mod was given from that mod's schema
                    var crate = shop.Seal(new Crate { Best = new Offer { Price = 10, Weight = 2.5f }, Label = "apples" });
                    log.Info($"C# crate {crate.Label} {crate.Best.Price} {crate.Best.Weight} {crate.Sealed}");
                }

                public void Update() { }
            }
            """, calls: [providerDll]);

        var (provider, code, message) = _host.Create(_cs, "Test.Kinds", providerFolder, entry: null);
        Assert.True(provider != 0, $"{code}: {message}");
        var (buyer, buyerCode, buyerMessage) = _host.Create(_cs, "Test.Buyer", buyerFolder, entry: null);
        Assert.True(buyer != 0, $"{buyerCode}: {buyerMessage}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, buyer, RmPhase.Start));

        var lua = LuaRuntime();
        var luaEntry = Path.Combine(_root, "LuaBuyer", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(luaEntry)!);
        File.WriteAllText(luaEntry, """
            local mod = {}
            local shop = readym.exports.Kinds.Shop
            function mod.start()
                print(shop.next(41), shop.shout("hey"), shop.echo("01234567-89ab-cdef-0123-456789abcdef"), shop.flip(1))
                print(shop.try_price("bread"), shop.try_price("gold"), shop.try_name(1))
                -- A record of options is a table; what it leaves out keeps what the record gives it
                print(shop.place{ label = "crate", rush = true }, shop.place{ count = 9 }, shop.place())
                local heard = shop.on_sold(function(item, mood) print("Lua heard", item, mood) end)
                shop.sell("bread")
                shop.off(heard)
                shop.sell("unheard")
                local crate = shop.seal{ best = { price = 10, weight = 2.5 }, label = "pears", mood = 2 }
                print("Lua crate", crate.label, crate.best.price, crate.best.weight, crate.sealed, crate.mood, shop.better{ price = 3 }.price)
                print(pcall(shop.shout, ("x"):rep(63)))
                print(pcall(function() return readym.exports.Kinds.Nope end))
            end
            return mod
            """);
        // The provider's structs as the relay tells a Lua part of them, from the schema its assembly carries: laid out
        // by the one rule
        var carried = LuaSchemaParser.Parse("""
            readym.struct("Kinds.Offer", { price = "i32", weight = "f32" })
            readym.struct("Kinds.Crate", { best = "Kinds.Offer", label = "str64", sealed = "bool", mood = "i32" })
            """, out _);
        var types = SchemaTypes.Resolve([carried], out _);
        var structs = string.Join(", ", carried.Structs.Select(t =>
        {
            var size = ShapeLayout.Of(t.Fields, types, out var offsets, out _);
            return $"[\"{t.Name}\"] = {{ size = {size}, fields = {{ {string.Join(", ", t.Fields.Select((x, i) => $"{x.Name} = {{ {offsets[i]}, \"{ShapeLayout.RuntimeKind(x, types)}\" }}"))} }} }}";
        }));
        var withStructs = SdkSchemaComposer.Compose([_host.SchemaWith(provider), $"return {{ __shapes = {{ structs = {{ {structs} }}, enums = {{}}, shapes = {{}} }} }}"]);
        var (luaBuyer, luaCode, luaMessage) = _host.Create(lua, "Test.LuaBuyer", Path.GetDirectoryName(luaEntry)!, luaEntry, withStructs);
        Assert.True(luaBuyer != 0, $"{luaCode}: {luaMessage}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(lua, luaBuyer, RmPhase.Start));

        Assert.Equal(
            [
                "42 HEY True Angry",
                "True 4 False 0 True bread",
                "crate x3 rush True; (no label) x9 rush False",
                "C# heard bread Angry",
                "C# crate apples 9 2.5 True",
                "42 HEY 01234567-89ab-cdef-0123-456789abcdef 2",
                "4 nil bread",
                "crate x3 rush True (no label) x9 rush False (no label) x3 rush False",
                "Lua heard bread 2",
                "Lua crate pears 9 2.5 true 2 2",
                "false shop.shout, argument 1 holds 62 bytes of text, got 63",
                "false Test.LuaBuyer/main.lua:15: readym.exports.Kinds has no 'Nope'",
            ],
            _host.Log.Lines);
        _host.Destroy(lua, luaBuyer);
        _host.Destroy(_cs, buyer);
        _host.Destroy(_cs, provider);
    }

    [Fact]
    public void A_mod_calls_another_mods_export_from_C_sharp_and_from_Lua_until_the_provider_is_gone()
    {
        var providerFolder = Path.Combine(_root, "Greeter");
        var providerDll = Emit(providerFolder, "Test.Greeter", """
            using ReadyM.Abi;
            using ReadyM.Abi.Server;
            using Greeting;
            namespace Greeting { [SdkExport] public interface IGreeter { string Greet(string name); int Greeted(); } }
            public sealed class Greeter(ILog log) : IAbiMod, IGreeter
            {
                private int _greeted;
                public void Start() => log.Info("greeter up");
                public void Update() { }
                public string Greet(string name) => $"Hello, {name}, #{++_greeted}";
                public int Greeted() => _greeted;
            }
            """);
        var fanFolder = Path.Combine(_root, "Fan");
        Emit(fanFolder, "Test.Fan", """
            using ReadyM.Abi.Server;
            using Greeting;
            public sealed class Fan(ILog log, IGreeter greeter) : IAbiMod
            {
                public void Start() => log.Info(greeter.Greet("Fan"));
                public void Update() => log.Info(greeter.Greeted().ToString());
            }
            """, calls: [providerDll]);
        Assert.Equal(["Test.Fan.dll"], Directory.GetFiles(fanFolder).Select(Path.GetFileName));   // the provider is never copied beside it
        using (var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(Path.Combine(fanFolder, "Test.Fan.dll"))))
        {
            var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            Assert.DoesNotContain("Test.Greeter", metadata.AssemblyReferences.Select(r => metadata.GetString(metadata.GetAssemblyReference(r).Name)));
        }


        var (provider, code, message) = _host.Create(_cs, "Test.Greeter", providerFolder, entry: null);
        Assert.True(provider != 0, $"{code}: {message}");
        Assert.Equal(2, _host.Routes.Count(r => r.Value == provider));
        var (fan, fanCode, fanMessage) = _host.Create(_cs, "Test.Fan", fanFolder, entry: null);
        Assert.True(fan != 0, $"{fanCode}: {fanMessage}");
        _host.Phase(_cs, fan, RmPhase.Start);

        var lua = LuaRuntime();
        var luaEntry = Path.Combine(_root, "LuaFan", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(luaEntry)!);
        File.WriteAllText(luaEntry, """
            local mod = {}
            function mod.start() print(readym.exports.Greeting.Greeter.greet("Lua"), readym.exports.Greeting.Greeter.greeted()) end
            function mod.update()
                local ok, err = pcall(readym.exports.Greeting.Greeter.greet, "late")
                print(ok, err)
            end
            return mod
            """);
        var (luaFan, luaCode, luaMessage) = _host.Create(lua, "Test.LuaFan", Path.GetDirectoryName(luaEntry)!, luaEntry, _host.SchemaWith(provider));
        Assert.True(luaFan != 0, $"{luaCode}: {luaMessage}");
        _host.Phase(lua, luaFan, RmPhase.Start);
        _host.Phase(_cs, fan, RmPhase.Update);

        // The provider goes: its routes with it, as the relay drops them
        _host.Destroy(_cs, provider);
        foreach (var fn in _host.Routes.Where(r => r.Value == provider).Select(r => r.Key).ToList())
            _host.Routes.Remove(fn);
        _host.Phase(lua, luaFan, RmPhase.Update);

        Assert.Equal(
            ["Hello, Fan, #1", "Hello, Lua, #2 2", "2", $"false greeter.greet: No function {FnOf("Greet"):x16}"],
            _host.Log.Lines);
        _host.Destroy(lua, luaFan);
        _host.Destroy(_cs, fan);
    }

    private string WriteLua(string mod, string lua)
    {
        var path = Path.Combine(_root, mod, "server", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, lua.Replace("\r\n", "\n"));
        return path;
    }

    // What the relay gives a Lua part that declares exports: the SDK's schema and the contracts it may provide
    private static string ProviderSchema(string entry)
    {
        var set = LuaContractParser.Parse(File.ReadAllText(entry));
        Assert.Empty(set.Errors);
        return SdkSchemaComposer.Compose([global::ReadyM.Abi.Server.SdkSchema.Lua, LuaContractSchema.Provides(set.Contracts)]);
    }

    private const string CounterLua = """
        ---@export
        ---@class Test.Counter
        local counter = {}
        local total = 0

        ---Adds to the total.
        ---@param amount i32
        ---@return i32
        function counter.add(amount) total = total + amount; return total end

        ---@param who string
        ---@return string
        function counter.label(who) return who .. " at " .. total end

        function counter.fail() error("counting went wrong") end

        ---@return i32
        function counter.bad_return() return "seven" end

        readym.provide("Test.Counter", counter)
        return {}
        """;

    [Fact]
    public void A_lua_mod_provides_the_contract_its_annotations_declare_and_C_sharp_and_Lua_call_it()
    {
        var lua = LuaRuntime();
        var providerEntry = WriteLua("Counter", CounterLua);
        var (provider, code, message) = _host.Create(lua, "Test.Counter", Path.GetDirectoryName(providerEntry)!, providerEntry, ProviderSchema(providerEntry));
        Assert.True(provider != 0, $"{code}: {message}");
        Assert.Equal(4, _host.Routes.Count(r => r.Value == provider));

        // C# sees the Lua contract through the generator reading the provider's Lua file
        var csFolder = Path.Combine(_root, "CsCounting");
        Emit(csFolder, "CsCounting", """
            using ReadyM.Abi.Server;
            public sealed class Counting(ILog log, Test.ICounter counter) : IAbiMod
            {
                public void Start() => log.Info($"{counter.Add(2)} {counter.Label("cs")}");
                public void Update()
                {
                    try { counter.Fail(); } catch (System.Exception e) { log.Info(e.Message); }
                    try { counter.BadReturn(); } catch (System.Exception e) { log.Info(e.Message); }
                }
            }
            """, lua: [providerEntry]);
        var (cs, csCode, csMessage) = _host.Create(_cs, "Test.CsCounting", csFolder, entry: null);
        Assert.True(cs != 0, $"{csCode}: {csMessage}");
        _host.Phase(_cs, cs, RmPhase.Start);
        _host.Phase(_cs, cs, RmPhase.Update);

        var luaEntry = WriteLua("LuaCounting", """
            local mod = {}
            function mod.start() print(readym.exports.Test.Counter.add(3), readym.exports.Test.Counter.label("lua")) end
            return mod
            """);
        var (luaFan, luaCode, luaMessage) = _host.Create(lua, "Test.LuaCounting", Path.GetDirectoryName(luaEntry)!, luaEntry, _host.SchemaWith(provider));
        Assert.True(luaFan != 0, $"{luaCode}: {luaMessage}");
        _host.Phase(lua, luaFan, RmPhase.Start);

        Assert.Equal(
            [
                "2 cs at 2",
                "Test.Counter/main.lua:15: counting went wrong",
                "counter.bad_return must return a 32-bit integer, got a string",
                "5 lua at 5",
            ],
            _host.Log.Lines.Select(l => l.Replace(_root + "/", "")));
        _host.Destroy(lua, luaFan);
        _host.Destroy(_cs, cs);
        _host.Destroy(lua, provider);
    }

    [Theory]
    [InlineData("readym.provide(\"Test.Other\", {})", "readym.provide: Test.Other is not declared with ---@export ---@class Test.Other in this mod's entry file")]
    [InlineData("readym.provide(\"Test.Counter\", { add = function() end })", "readym.provide: Test.Counter declares ")]
    public void Providing_what_is_not_declared_or_not_implemented_fails_create(string provide, string expected)
    {
        var lua = LuaRuntime();
        var entry = WriteLua("Bad", CounterLua.Replace("readym.provide(\"Test.Counter\", counter)", provide));

        var (instance, code, message) = _host.Create(lua, "Test.Bad", Path.GetDirectoryName(entry)!, entry, ProviderSchema(entry));

        Assert.Equal((0, RmStatus.Error), (instance, code));
        Assert.Contains(expected, message);
        Assert.Empty(_host.Routes);
    }

    private static ulong FnOf(string method)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes($"Greeting.IGreeter.{method}(System.String)"))
            hash = (hash ^ b) * 0x100000001b3UL;
        return hash;
    }

    private static RmRuntimeApi* LuaRuntime()
    {
        if (!NativeLibrary.TryLoad("readym_lua", typeof(ExportsTests).Assembly, null, out var library))
            Assert.Skip("readym_lua is not built");
        var get = (delegate* unmanaged<RmRuntimeApi**, int>)NativeLibrary.GetExport(library, "rm_get_runtime_api");
        RmRuntimeApi* api;
        get(&api);
        return api;
    }
}
