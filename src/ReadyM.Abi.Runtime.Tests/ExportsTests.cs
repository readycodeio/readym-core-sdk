using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReadyM.Abi;
using ReadyM.Abi.Generators;
using ReadyM.Abi.Runtime.CoreClr;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

// One mod calling another's export: a contracts assembly compiled with the generator, a C# mod providing it, a C# mod and
// a Lua mod calling it through the host, and the provider's destruction leaving a clean error behind.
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

    private static string Emit(string folder, string name, string source, bool generate, params string[] references)
    {
        Directory.CreateDirectory(folder);
        Compilation compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)],
            Platform().Concat(references.Select(r => MetadataReference.CreateFromFile(r))),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        if (generate)
            CSharpGeneratorDriver.Create(new SdkExportGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out compilation, out _);

        var path = Path.Combine(folder, name + ".dll");
        var result = compilation.Emit(path);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return path;
    }

    [Fact]
    public void A_mod_calls_another_mods_export_from_C_sharp_and_from_Lua_until_the_provider_is_gone()
    {
        var providerFolder = Path.Combine(_root, "Greeter");
        var contracts = Emit(providerFolder, "Test.Contracts", """
            using ReadyM.Abi;
            namespace Test.Contracts;
            [SdkExport] public interface IGreeter { string Greet(string name); int Greeted(); }
            """, generate: true);
        Emit(providerFolder, "Greeter", """
            using ReadyM.Abi.Server;
            using Test.Contracts;
            public sealed class Greeter(ILog log) : IAbiMod, IGreeter
            {
                private int _greeted;
                public void Start() => log.Info("greeter up");
                public void Update() { }
                public string Greet(string name) => $"Hello, {name}, #{++_greeted}";
                public int Greeted() => _greeted;
            }
            """, generate: false, contracts);
        var fanFolder = Path.Combine(_root, "Fan");
        Emit(fanFolder, "Fan", """
            using ReadyM.Abi.Server;
            using Test.Contracts;
            public sealed class Fan(ILog log, IGreeter greeter) : IAbiMod
            {
                public void Start() => log.Info(greeter.Greet("Fan"));
                public void Update() => log.Info(greeter.Greeted().ToString());
            }
            """, generate: false, contracts);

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
            function mod.start() print(readym.greeter.greet("Lua"), readym.greeter.greeted()) end
            function mod.update()
                local ok, err = pcall(readym.greeter.greet, "late")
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
            ["Hello, Fan, #1", "Hello, Lua, #2\t2", "2", $"false\tgreeter.greet: No function {FnOf("Greet"):x16}"],
            _host.Log.Lines);
        _host.Destroy(lua, luaFan);
        _host.Destroy(_cs, fan);
    }

    private static ulong FnOf(string method)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes($"Test.Contracts.IGreeter.{method}(System.String)"))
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
