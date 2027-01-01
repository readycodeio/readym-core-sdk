using Neo.IronLua;
using ReadyM.Api.Idents;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Lua;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests;

public sealed class LuaEntityServiceTests : Client.ClientSdkTest
{
    private LuaMod Start()
    {
        var mod = new LuaMod("Queries", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(IEntities).Assembly, typeof(LuaEntityServiceTests).Assembly]), new FailOnErrorLogger(), client: true);
        mod.Start(Container, "client");
        return mod;
    }

    [Fact]
    public void Explicit_entity_walks_refresh_on_each_iteration()
    {
        using var mod = Start();

        SpawnMonster(level: 3);
        mod.Globals["spawn"] = new Action(() => SpawnMonster(level: 7));
        var result = mod.RunForTests("""
            local entities = services[Entities]
            local walk = entities.Query[Monster]:Entities()
            local total = 0
            for row in walk do total = total + row.Level end
            spawn()
            local after = 0
            for row in walk do after = after + row.Level end
            return total, after
            """);
        Assert.Equal(3, Convert.ToInt32(result[0]));
        Assert.Equal(10, Convert.ToInt32(result[1]));
    }

    [Fact]
    public void Entity_lifecycle_handlers_can_subscribe_and_unsubscribe_without_an_entity_adapter()
    {
        using var mod = Start();
        mod.RunForTests("""
            created, deleted = 0, 0
            stop = entityEvents.OnCreated[Monster](function(row) created = created + 1 end)
            entityEvents.OnDeleted[Monster](function(row) deleted = row.Level end)
            """);
        var first = SpawnMonster(level: 5);
        mod.RunForTests("stop()");
        SpawnMonster();
        Assert.True(Entities.Delete(first));
        var counts = mod.RunForTests("return created, deleted");
        Assert.Equal(1, Convert.ToInt32(counts[0]));
        Assert.Equal(5, Convert.ToInt32(counts[1]));
    }
}

public sealed class LuaAdapterTests
{
    private static EventContext Event(ushort id) => new(new PlayerId(id), false, new EventCancellation(), default);

    [Theory]
    [InlineData("Replication = Replication.OwnershipBased", "OwnershipBased")]
    [InlineData("Policy = Policy.SubjectOwner", "OwnershipBased")]
    [InlineData("Policy = Policy.Anyone", "Anyone")]
    [InlineData("Policy = Policy.ServerAuthoritative", "ServerAuthoritative")]
    [InlineData("Policy = Policy.AreaMaster", "MasterClientBased")]
    [InlineData("Policy = Policy.CellMaster", "MasterClientBased")]
    public void Event_declarations_generate_partial_properties(string option, string expected)
    {
        using var mod = new LuaMod("Events", AppContext.BaseDirectory, new LuaTypes([typeof(EventContext).Assembly]),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var options = (LuaTable)mod.RunForTests($$"""
            return { Scope = EventScope.Server, {{option}}, Fields = { Count = "int" } }
            """)[0];
        var declaration = LuaReading.Event("Cheer", options);
        var source = LuaModSource.Types("Messages", [declaration]);
        Assert.Contains($"[GameEvent(Replication.{expected}, Scope = EventScope.Server)]", source);
        Assert.Contains("public partial global::System.Int32 Count { get; set; }", source);
    }

    [Fact]
    public void Print_and_warn_format_snapshots_with_lua_tostring_and_preserve_levels()
    {
        var log = new BugReports.CapturingLogger();
        using var mod = new LuaMod("Keys", AppContext.BaseDirectory, new LuaTypes([typeof(EventContext).Assembly]), log);
        mod.Globals["ctx"] = LuaArgument.ByValue(Event(7)).Value;
        mod.RunForTests("""
            assert(type(print) == "function" and type(warn) == "function")
            local named = setmetatable({}, { __tostring = function() return "Ada" end })
            print("id", ctx.Origin, nil, true, named)
            warn(ctx.Origin, "two\twords", nil)
            """);
        Assert.Equal([
            (Microsoft.Extensions.Logging.LogLevel.Information, "[Keys] id PlayerId[7] nil true Ada"),
            (Microsoft.Extensions.Logging.LogLevel.Warning, "[Keys] PlayerId[7] two\twords nil")
        ], log.Entries);
    }

    private sealed class Listener(bool failOnDispose = false) : IDisposable
    {
        public int Disposals { get; private set; }
        public IDisposable Current => this;

        public IDisposable Subscribe(Action callback)
        {
            callback();
            return this;
        }

        public void Dispose()
        {
            Disposals++;
            if (failOnDispose)
                throw new InvalidOperationException("Failed to unsubscribe");
        }
    }

    [Fact]
    public void Client_owns_private_subscriptions_and_exposes_only_their_public_contract()
    {
        var listener = new Listener();
        using (var mod = new LuaMod("Hooks", AppContext.BaseDirectory, new LuaTypes([typeof(EventContext).Assembly]),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, client: true))
        {
            mod.Globals["hooks"] = new LuaObject(mod.Bindings, listener);
            mod.RunForTests("""
                local called = false
                local subscription = hooks:Subscribe(callback(clr.System.Action, function() called = true end))
                track(subscription)
                assert(called and rawequal(subscription, hooks.Current))
                assert(not pcall(function() return subscription.Disposals end))
                assert(not pcall(function() return subscription.Subscribe end))
                assert(subscription.Dispose ~= nil)
                """);
            Assert.Equal(0, listener.Disposals);
        }
        Assert.Equal(1, listener.Disposals);
    }

    [Fact]
    public void Registration_returned_after_a_callback_stops_the_client_is_released_immediately()
    {
        var log = new ErrorRecordingLogger();
        var listener = new Listener();
        using (var mod = new LuaMod("Hooks", AppContext.BaseDirectory, new LuaTypes([typeof(EventContext).Assembly]), log, client: true))
        {
            mod.Globals["hooks"] = new LuaObject(mod.Bindings, listener);
            mod.RunForTests("""
                local handler = callback(clr.System.Action, function() error("failed during registration") end)
                stop = track(hooks:Subscribe(handler))
                """);
            Assert.Contains("client callback failed", Assert.Single(log.Errors));
            Assert.Equal(1, listener.Disposals);
            mod.RunForTests("stop()");
        }
        Assert.Equal(1, listener.Disposals);
    }

    [Fact]
    public void Teardown_logs_a_failed_registration_disposal_and_releases_the_rest()
    {
        var log = new ErrorRecordingLogger();
        var broken = new Listener(failOnDispose: true);
        var other = new Listener();
        using (var mod = new LuaMod("Hooks", AppContext.BaseDirectory, new LuaTypes([typeof(EventContext).Assembly]), log))
        {
            mod.Globals["broken"] = broken;
            mod.Globals["other"] = other;
            mod.RunForTests("track(broken) track(other)");
        }
        Assert.Equal(1, broken.Disposals);
        Assert.Equal(1, other.Disposals);
        Assert.Contains("Hooks", Assert.Single(log.Errors));
        Assert.Equal("Failed to unsubscribe", Assert.Single(log.Exceptions)!.Message);
    }

    public sealed class Transport
    {
        public (PlayerId Recipient, PlayerId Winner) Sent { get; private set; }

        public void SendWinner(PlayerId recipient, PlayerId winner) => Sent = (recipient, winner);
    }

    [Fact]
    public void Rpc_send_uses_typed_copies_without_enabling_snapshot_exports_to_object()
    {
        using var mod = new LuaMod("Keys", AppContext.BaseDirectory, new LuaTypes([typeof(EventContext).Assembly]),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var handler = new Transport();
        var rpc = new LuaRpc("Results", new LuaTable
        {
            ["Winner"] = new LuaMessage(LuaDirection.ServerToClient, null, [mod.Bindings.TypeTable(typeof(PlayerId))]),
        });
        rpc.Bind(mod, handler);
        mod.Globals["rpc"] = rpc;
        mod.Globals["ctx"] = LuaArgument.ByValue(Event(7)).Value;
        mod.Globals["winner"] = LuaArgument.ByValue(new PlayerId(8)).Value;
        mod.Globals["sink"] = new Action<object>(_ => { });
        mod.RunForTests("""
            rpc:SendWinner(ctx.Origin, winner)
            assert(not pcall(function() sink(ctx.Origin) end))
            assert(not pcall(function() rpc:SendWinner(ctx.Origin, winner, nil) end))
            """);
        Assert.Equal((new PlayerId(7), new PlayerId(8)), handler.Sent);
    }

    [Fact]
    public void Event_declarations_cannot_mix_replication_and_policy()
    {
        var options = new LuaTable
        {
            ["Scope"] = ReadyM.SDK.Attributes.EventScope.Server,
            ["Replication"] = ReadyM.SDK.Attributes.Replication.Anyone,
            ["Policy"] = "Anyone",
        };
        var error = Assert.Throws<ArgumentException>(() => LuaReading.Event("Cheer", options));
        Assert.Contains("Replication", error.Message);
        Assert.Contains("Policy", error.Message);
    }

    public sealed class Source
    {
        public PlayerId Origin => new(7);
        public PlayerId Field = new(7);
        public PlayerId? Optional => Origin;
        public List<PlayerId> Ids { get; } = [new(7), new(8)];
        public object Box { get; } = new PlayerId(7);
        public event Action<PlayerId>? Changed;
        public void Notify() => Changed?.Invoke(Origin);

        public PlayerId Read() => Origin;
        public bool TryRead(out PlayerId id) { id = Origin; return true; }
    }

    [Fact]
    public void Reflected_values_match_native_keys_and_keep_existing_boxes_distinct()
    {
        using var lua = new Neo.IronLua.Lua();
        var bindings = new LuaBindings(lua, new LuaMods());
        var env = lua.CreateEnvironment();
        var source = new Source();
        env["adapter"] = new LuaObject(bindings, source);
        env["direct"] = source;
        env["context"] = bindings.ToLua(Event(7), typeof(EventContext));
        var result = env.DoChunk("""
            local hits = { [context.Origin] = 10 }
            local found, id = adapter:TryRead()
            assert(found and hits[id] == 10)
            assert(hits[adapter.Origin] == 10 and hits[adapter:Read()] == 10)
            assert(rawget(hits, adapter.Field) == 10 and hits[adapter.Optional] == 10)
            assert(hits[adapter.Ids[0]] == 10 and hits[adapter.Ids[1]] == nil)
            assert(rawequal(adapter.Origin, direct.Origin))
            assert(rawequal(adapter.Box, direct.Box) and hits[adapter.Box] == nil)
            local copy = clone(adapter.Origin)
            hits[copy] = 20
            assert(hits[adapter.Origin] == 10 and hits[copy] == 20)
            return adapter.Origin, adapter.Box
            """, "keys.lua");
        Assert.Equal(source.Origin, Assert.IsType<PlayerId>(result[0]));
        Assert.Same(source.Box, result[1]);
    }

    [Fact]
    public void Event_callbacks_keep_player_keys_across_invocations()
    {
        using var lua = new Neo.IronLua.Lua();
        var callback = lua.CreateEnvironment().DoChunk("""
            local hits = {}
            return function(ctx)
                hits[ctx.Origin] = (hits[ctx.Origin] or 0) + 1
                return hits[ctx.Origin]
            end
            """, "events.lua")[0];
        var count = (Func<EventContext, int>)new LuaBindings(lua, new LuaMods()).Create(typeof(Func<EventContext, int>), callback);
        Assert.Equal(1, count(Event(7)));
        Assert.Equal(1, count(Event(9)));
        Assert.Equal(2, count(Event(7)));
    }

    [Fact]
    public void Subscribed_event_arguments_are_the_same_keys_as_reflected_members()
    {
        using var mod = new LuaMod("Keys", AppContext.BaseDirectory, new LuaTypes([typeof(Source).Assembly]),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var source = new Source();
        mod.Globals["source"] = source;
        mod.RunForTests("""
            hits = {}
            stop = subscribe(source.Changed, function(id)
                hits[id] = (hits[id] or 0) + 1
            end)
            """);
        source.Notify();
        source.Notify();
        mod.RunForTests("stop()");
        source.Notify();
        Assert.Equal(2, Convert.ToInt32(mod.RunForTests("return hits[source.Origin]")[0]));
    }

    [Fact]
    public void List_iteration_preserves_value_keys_and_zero_based_indexes()
    {
        using var lua = new Neo.IronLua.Lua();
        var bindings = new LuaBindings(lua, new LuaMods());
        var env = lua.CreateEnvironment();
        env["adapter"] = new LuaObject(bindings, new Source());
        env.DoChunk("""
            local ids = adapter.Ids
            assert(#ids == 2 and ids[2] == nil)
            local n = 0
            for id in ids do
                assert(rawequal(id, ids[n]))
                n = n + 1
            end
            assert(n == 2)
            ids:Add(ids[0])
            assert(#ids == 3 and rawequal(ids[2], ids[0]))
            """, "list.lua");
    }
}
