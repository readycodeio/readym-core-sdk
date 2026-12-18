using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReadyM.Abi;
using ReadyM.Abi.Runtime.CoreClr;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

// The C# runtime through a fake host: a compiled mod created, started, ticked and destroyed; what it refuses; and that a
// destroyed mod's load context really unloads.
[Collection(nameof(FakeHost))]
public sealed unsafe class CoreClrRuntimeTests : IDisposable
{
    private readonly FakeHost _host = new();
    private readonly RmRuntimeApi* _runtime = (RmRuntimeApi*)CoreClrRuntime.GetRuntimeApi();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-cs-tests", Guid.NewGuid().ToString("N"));

    public CoreClrRuntimeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { /* an unloaded assembly can hold its file for a moment */ }
    }

    private const string TickingMod = """
        using ReadyM.Abi.Server;
        public sealed class TickingMod(ILog log, INetworkTime time) : IAbiMod, System.IDisposable
        {
            private int _frames;
            public void Start() => log.Info("TickingMod created");
            public void Update()
            {
                if (++_frames % 60 == 0)
                    log.Info($"TickingMod frame {_frames}, network time {time.GetCurrentTime()}");
            }
            public void Dispose() => log.Info("TickingMod disposed");
        }
        """;

    private string Compile(string name, string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(IAbiMod).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(RmStatus).Assembly.Location));
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        var result = compilation.Emit(Path.Combine(folder, name + ".dll"));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return folder;
    }

    [Fact]
    public void A_mod_logs_on_start_every_60_updates_with_the_clock_and_on_destroy()
    {
        var folder = Compile("TickingMod", TickingMod);

        var (instance, code, message) = _host.Create(_runtime, "Test.Ticking", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_runtime, instance, RmPhase.Start));
        for (var frame = 1; frame <= 120; frame++)
        {
            _host.Clock.Now = (uint)(1000 + frame);
            Assert.Equal((RmStatus.Ok, ""), _host.Phase(_runtime, instance, RmPhase.Update));
        }

        _runtime->Destroy(instance);

        Assert.Equal(
            ["TickingMod created", "TickingMod frame 60, network time 1060", "TickingMod frame 120, network time 1120", "TickingMod disposed"],
            _host.Log.Lines);
        Assert.All(FakeHost.Callers, c => Assert.Equal(instance, c));
    }

    [Fact]
    public void Join_handlers_and_timers_call_back_into_the_mod_until_it_is_destroyed()
    {
        var folder = Compile("Events", """
            using ReadyM.Abi.Server;
            public sealed class Events(ILog log, IPlayers players, ITimers timers) : IAbiMod
            {
                private int _left;
                public void Start()
                {
                    players.OnJoined(p => log.Info($"joined {p}"));
                    _left = players.OnLeft(p => log.Info($"left {p}"));
                    timers.After(1.5, () => log.Info("timer"));
                }
                public void Update() => players.Off(_left);
            }
            """);
        var before = SdkCallbacks.Count;

        var (instance, code, message) = _host.Create(_runtime, "Test.Events", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        _host.Phase(_runtime, instance, RmPhase.Start);
        Assert.Equal(before + 3, SdkCallbacks.Count);
        _host.Players.Join(4);
        _host.Timers.FireAll();
        Assert.Equal(before + 2, SdkCallbacks.Count);   // the fired timer was released
        _host.Phase(_runtime, instance, RmPhase.Update);
        _host.Players.Leave(4);
        Assert.Equal(before + 1, SdkCallbacks.Count);   // and the subscription Off ended
        _host.Destroy(_runtime, instance);
        _host.Players.Join(5);

        Assert.Equal(["joined 4", "timer"], _host.Log.Lines);
        Assert.Equal(before, SdkCallbacks.Count);
        Assert.Empty(_host.CallbackErrors);
    }

    [Fact]
    public void A_folder_with_no_IAbiMod_is_NoEntry_and_not_an_error()
    {
        var folder = Compile("Library", "public static class Helpers { public static int Two() => 2; }");

        var (instance, code, message) = _host.Create(_runtime, "Test.Library", folder, entry: null);

        Assert.Equal(0, instance);
        Assert.Equal(RmStatus.NoEntry, code);
        Assert.Equal($"Mod Test.Library: no type in {folder} implements IAbiMod", message);
    }

    [Fact]
    public void A_constructor_that_throws_fails_create_with_its_message()
    {
        var folder = Compile("Broken", """
            using ReadyM.Abi.Server;
            public sealed class Broken : IAbiMod
            {
                public Broken(ILog log) => throw new System.InvalidOperationException("no config");
                public void Start() { }
                public void Update() { }
            }
            """);

        var (instance, code, message) = _host.Create(_runtime, "Test.Broken", folder, entry: null);

        Assert.Equal(0, instance);
        Assert.Equal(RmStatus.Error, code);
        Assert.Equal("InvalidOperationException: no config", message);
    }

    [Fact]
    public void A_constructor_asking_for_something_the_host_does_not_export_fails_create()
    {
        var folder = Compile("Greedy", """
            using ReadyM.Abi.Server;
            public sealed class Greedy(System.IServiceProvider services) : IAbiMod
            {
                public void Start() { }
                public void Update() { }
            }
            """);

        var (_, code, message) = _host.Create(_runtime, "Test.Greedy", folder, entry: null);

        Assert.Equal(RmStatus.Error, code);
        Assert.Equal("InvalidOperationException: Greedy asks for System.IServiceProvider, which the host does not export", message);
    }

    [Fact]
    public void An_update_that_throws_returns_Error_with_its_message_and_the_mod_keeps_running()
    {
        var folder = Compile("Flaky", """
            using ReadyM.Abi.Server;
            public sealed class Flaky(ILog log) : IAbiMod
            {
                private int _n;
                public void Start() { }
                public void Update()
                {
                    if (++_n == 1) throw new System.ArgumentException("first frame");
                    log.Info($"frame {_n}");
                }
            }
            """);
        var (instance, _, _) = _host.Create(_runtime, "Test.Flaky", folder, entry: null);

        Assert.Equal((RmStatus.Error, "ArgumentException: first frame"), _host.Phase(_runtime, instance, RmPhase.Update));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_runtime, instance, RmPhase.Update));
        _runtime->Destroy(instance);

        Assert.Equal(["frame 2"], _host.Log.Lines);
    }

    [Fact]
    public void A_destroyed_mod_leaves_no_load_context_behind()
    {
        var folder = Compile("Unloadable", TickingMod.Replace("TickingMod", "Unloadable"));
        CreateStartDestroy(folder);

        for (var i = 0; i < 20 && AssemblyLoadContext.All.Any(c => c.Name == "abi:Test.Unloadable"); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.DoesNotContain(AssemblyLoadContext.All, c => c.Name == "abi:Test.Unloadable");
    }

    // Its own frame, so no local keeps the mod's context reachable while the test waits for it to unload
    private void CreateStartDestroy(string folder)
    {
        var (instance, _, _) = _host.Create(_runtime, "Test.Unloadable", folder, entry: null);
        _host.Phase(_runtime, instance, RmPhase.Start);
        _runtime->Destroy(instance);
    }
}

[CollectionDefinition(nameof(FakeHost), DisableParallelization = true)]
public sealed class FakeHostCollection;
