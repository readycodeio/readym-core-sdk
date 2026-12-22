using System.Runtime.InteropServices;
using ReadyM.Abi;

namespace ReadyM.Abi.Runtime.Tests;

// The native Lua runtime through a fake host: a mod created, started, ticked and destroyed; the sandbox it runs in; the
// errors it reports; and every value kind across the marshaller, limits included. Skipped when readym_lua is not built.
[Collection(nameof(FakeHost))]
public sealed unsafe class LuaRuntimeTests : IDisposable
{
    private readonly List<FakeHost> _hosts = [];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-lua-tests", Guid.NewGuid().ToString("N"));

    public LuaRuntimeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _hosts.ForEach(h => h.Dispose());
        Directory.Delete(_root, true);
    }

    private static RmRuntimeApi* Runtime()
    {
        if (!NativeLibrary.TryLoad("readym_lua", typeof(LuaRuntimeTests).Assembly, null, out var library))
            Assert.Skip("readym_lua is not built: cmake -S src/ReadyM.Lua -B src/ReadyM.Lua/build -DCMAKE_BUILD_TYPE=Release && cmake --build src/ReadyM.Lua/build");

        var get = (delegate* unmanaged<RmRuntimeApi**, int>)NativeLibrary.GetExport(library, "rm_get_runtime_api");
        RmRuntimeApi* api;
        Assert.Equal(RmStatus.Ok, get(&api));
        return api;
    }

    private FakeHost Host(Func<FakeHost, Dictionary<ulong, RmDispatch>>? table = null, string? schema = null)
    {
        var host = new FakeHost(table, schema);
        _hosts.Add(host);
        return host;
    }

    private string Entry(string name, string lua)
    {
        var path = Path.Combine(_root, name, "server", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, lua.Replace("\r\n", "\n"));
        return path;
    }

    [Fact]
    public void A_mod_logs_on_start_and_every_60_updates_with_the_clock()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Ticking", """
            local mod, frames = {}, 0

            function mod.start()
                readym.log.info("HelloLua created")
            end

            function mod.update()
                frames = frames + 1
                if frames % 60 == 0 then
                    readym.log.info(("HelloLua frame %d, network time %d"):format(frames, readym.network_time.get_current_time()))
                end
            end

            return mod
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Ticking", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), host.Phase(runtime, instance, RmPhase.Start));
        for (var frame = 1; frame <= 120; frame++)
        {
            host.Clock.Now = (uint)(2000 + frame);
            Assert.Equal((RmStatus.Ok, ""), host.Phase(runtime, instance, RmPhase.Update));
        }

        runtime->Destroy(instance);

        Assert.Equal(["HelloLua created", "HelloLua frame 60, network time 2060", "HelloLua frame 120, network time 2120"], host.Log.Lines);
        Assert.Equal(5, FakeHost.Callers.Count);
        Assert.All(FakeHost.Callers, c => Assert.Equal(instance, c));
    }

    [Fact]
    public void A_mod_without_start_or_update_still_runs_every_phase()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Empty", "return {}");

        var (instance, _, _) = host.Create(runtime, "Test.Empty", Path.GetDirectoryName(entry)!, entry);

        Assert.Equal((RmStatus.Ok, ""), host.Phase(runtime, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), host.Phase(runtime, instance, RmPhase.Update));
        runtime->Destroy(instance);
    }

    [Fact]
    public void The_sandbox_has_no_files_os_debug_modules_or_binary_chunks()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Sandbox", """
            local seen = {}
            for _, name in ipairs({ "io", "os", "debug", "package", "require", "dofile", "loadfile" }) do
                seen[#seen + 1] = name .. "=" .. type(_G[name])
            end
            seen[#seen + 1] = "string.dump=" .. type(string.dump)
            readym.log.info(table.concat(seen, ","))

            local binary, err = load("\27Lua")
            readym.log.info(tostring(binary) .. " " .. err)
            readym.log.info(tostring(load("return 1 + 1")()))
            readym.log.info(tostring(load("return x", "chunk", "t", { x = "from env" })()))
            return {}
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Sandbox", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        runtime->Destroy(instance);

        Assert.Equal(
            [
                "io=nil,os=nil,debug=nil,package=nil,require=nil,dofile=nil,loadfile=nil,string.dump=nil",
                "nil attempt to load a binary chunk (mode is 't')",
                "2",
                "from env",
            ],
            host.Log.Lines);
    }

    [Fact]
    public void Print_writes_its_arguments_space_separated_to_the_log_and_the_players_export_answers()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Print", """
            print("a", 1, nil, true, 2.5)
            readym.log.warn("careful")
            readym.log.error("broken")
            print(readym.players.count(), readym.players.get_ready_m_id(7), "[" .. readym.players.get_ready_m_id(8) .. "]")
            readym.players.kick(9)
            return {}
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Print", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        runtime->Destroy(instance);

        Assert.Equal(["a 1 nil true 2.5", "WARN careful", "ERROR broken", "3 4f2c-readym-id []"], host.Log.Lines);
        Assert.Equal([9u], host.Players.Kicked);
    }

    [Fact]
    public void Join_and_leave_handlers_and_a_timer_call_back_into_the_mod_and_a_fired_timer_is_released()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Events", """
            local mod, fired = {}, 0
            readym.players.on_joined(function(p) print("joined", p) end)
            readym.players.on_left(function(p) print("left", p) end)
            readym.timers.after(2.5, function() fired = fired + 1; print("timer", fired) end)
            readym.players.on_joined(function(p) if p == 13 then error("unlucky " .. p) end end)
            return mod
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Events", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        host.Players.Join(7);
        host.Players.Leave(7);
        Assert.Equal(2.5, Assert.Single(host.Timers.Pending).Seconds);
        var timer = host.Timers.Pending[0].Callback;
        host.Timers.FireAll();
        timer();   // after its release: the function is gone from the mod's state
        host.Players.Join(13);
        host.Destroy(runtime, instance);
        host.Players.Join(8);   // after destroy: nothing reaches the mod

        Assert.Equal(["joined 7", "left 7", "timer 1", "joined 13"], host.Log.Lines);
        Assert.Equal(["No function is registered under that ref: it was released", "Test.Events/main.lua:5: unlucky 13"], host.CallbackErrors);
    }

    [Fact]
    public void A_handler_nothing_in_the_mod_references_survives_full_collections_while_subscribed()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Anchored", """
            -- an anonymous closure over a table only it references: the registry is all that keeps them
            do
                local greeting = { text = "still here" }
                readym.players.on_joined(function(p) print(greeting.text, p) end)
            end
            collectgarbage("collect")
            collectgarbage("collect")
            return { update = function() collectgarbage("collect") end }
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Anchored", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        host.Phase(runtime, instance, RmPhase.Update);
        host.Players.Join(11);
        host.Destroy(runtime, instance);

        Assert.Equal(["still here 11"], host.Log.Lines);
        Assert.Empty(host.CallbackErrors);
    }

    [Fact]
    public void Off_ends_a_subscription_and_releases_its_function_so_the_mod_never_hears_of_it_again()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Off", """
            local mod, joined = {}, nil
            joined = readym.players.on_joined(function(p) print("joined", p) end)
            local left = readym.players.on_left(function(p) print("left", p) end)
            print("subscriptions", joined, left)
            function mod.update() readym.players.off(joined) end
            return mod
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Off", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        host.Players.Join(1);
        host.Phase(runtime, instance, RmPhase.Update);
        host.Players.Join(2);
        host.Players.Leave(2);
        host.Destroy(runtime, instance);

        Assert.Equal(["subscriptions 1 2", "joined 1", "left 2"], host.Log.Lines);
        Assert.Single(host.Released);
        Assert.Equal(1, host.Players.Subscriptions);
    }

    [Fact]
    public void A_syntax_error_fails_create_with_the_file_and_line()
    {
        var runtime = Runtime();
        var entry = Entry("Syntax", "local ok = 1\nlocal x = = 2\nreturn {}");

        var (instance, code, message) = Host().Create(runtime, "Test.Syntax", Path.GetDirectoryName(entry)!, entry);

        Assert.Equal(0, instance);
        Assert.Equal(RmStatus.Error, code);
        Assert.Equal("Test.Syntax/main.lua:2: unexpected symbol near '='", message);
    }

    [Fact]
    public void An_entry_that_returns_no_table_fails_create()
    {
        var runtime = Runtime();
        var entry = Entry("NoTable", "local x = 1");

        var (_, code, message) = Host().Create(runtime, "Test.NoTable", Path.GetDirectoryName(entry)!, entry);

        Assert.Equal(RmStatus.Error, code);
        Assert.Equal("Test.NoTable/main.lua must return a table of the mod's functions, returned nil", message);
    }

    [Fact]
    public void An_update_that_errors_returns_Error_with_its_line_and_the_mod_keeps_running()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Flaky", """
            local mod, n = {}, 0
            function mod.update()
                n = n + 1
                if n == 1 then error("first frame") end
                readym.log.info("frame " .. n)
            end
            return mod
            """);
        var (instance, _, _) = host.Create(runtime, "Test.Flaky", Path.GetDirectoryName(entry)!, entry);

        Assert.Equal((RmStatus.Error, "Test.Flaky/main.lua:4: first frame"), host.Phase(runtime, instance, RmPhase.Update));
        Assert.Equal((RmStatus.Ok, ""), host.Phase(runtime, instance, RmPhase.Update));
        runtime->Destroy(instance);

        Assert.Equal(["frame 2"], host.Log.Lines);
    }

    [Fact]
    public void A_call_with_the_wrong_argument_count_is_a_lua_error_naming_the_function()
    {
        var runtime = Runtime();
        var host = Host();
        var entry = Entry("Counts", """
            local _, few = pcall(readym.log.info)
            local _, many = pcall(readym.network_time.get_current_time, 1)
            readym.log.info(few)
            readym.log.info(many)
            return {}
            """);

        var (instance, _, _) = host.Create(runtime, "Test.Counts", Path.GetDirectoryName(entry)!, entry);
        runtime->Destroy(instance);

        Assert.Equal(["log.info expects 1 argument(s), got 0", "network_time.get_current_time expects 0 argument(s), got 1"], host.Log.Lines);
    }

    [Fact]
    public void Every_value_kind_crosses_at_its_limits_and_out_of_range_values_are_refused()
    {
        var runtime = Runtime();
        var probe = new EchoProbe();
        var host = Host(_ => SdkExports.Build(probe), SdkSchema.Lua);
        var entry = Entry("Probe", """
            local p = readym.probe
            p.say(table.concat({ p.echo32(-2147483648), p.echo_u32(4294967295), p.echo64(math.mininteger),
                                 p.echo_f(0.5), tostring(p.echo_b(true)), tostring(p.echo_b(false)), p.shout("zażółć") }, ","))
            for _, case in ipairs({ { p.echo32, 2147483648 }, { p.echo_u32, -1 }, { p.echo_b, 1 }, { p.echo64, 1.5 } }) do
                local ok, err = pcall(case[1], case[2])
                p.say(tostring(ok) .. " " .. err)
            end
            return {}
            """);

        var (instance, code, message) = host.Create(runtime, "Test.Probe", Path.GetDirectoryName(entry)!, entry);
        Assert.True(instance != 0, $"{code}: {message}");
        runtime->Destroy(instance);

        Assert.Equal("-2147483648,4294967295,-9223372036854775808,0.5,true,false,ZAŻÓŁĆ!", probe.Said[0]);
        Assert.Equal(5, probe.Said.Count);
        Assert.Matches(@"^false bad argument #1 to '.*' \(out of range for a 32-bit integer\)$", probe.Said[1]);
        Assert.Matches(@"^false bad argument #1 to '.*' \(out of range for an unsigned 32-bit integer\)$", probe.Said[2]);
        Assert.Matches(@"^false bad argument #1 to '.*' \(boolean expected, got number\)$", probe.Said[3]);
        Assert.Matches(@"^false bad argument #1 to '.*' \(number has no integer representation\)$", probe.Said[4]);
        Assert.Equal(["Echo32(-2147483648)", "EchoU32(4294967295)", "Echo64(-9223372036854775808)", "EchoF(0.5)", "EchoB(True)", "EchoB(False)"], probe.Calls);
    }

    private sealed class EchoProbe : IProbe
    {
        public List<string> Calls { get; } = [];
        public List<string> Said { get; } = [];

        private T Echo<T>(string call, T value)
        {
            Calls.Add(call);
            return value;
        }

        public int Echo32(int value) => Echo(FormattableString.Invariant($"Echo32({value})"), value);
        public uint EchoU32(uint value) => Echo(FormattableString.Invariant($"EchoU32({value})"), value);
        public long Echo64(long value) => Echo(FormattableString.Invariant($"Echo64({value})"), value);
        public double EchoF(double value) => Echo(FormattableString.Invariant($"EchoF({value})"), value);
        public bool EchoB(bool value) => Echo($"EchoB({value})", value);
        public void Say(string text) => Said.Add(text);
        public string Shout(string text) => text.ToUpperInvariant() + "!";
    }
}
