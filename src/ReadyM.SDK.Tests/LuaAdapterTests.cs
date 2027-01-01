using Neo.IronLua;
using ReadyM.Api.Idents;
using ReadyM.SDK.Events;
using ReadyM.SDK.Lua;

namespace ReadyM.SDK.Tests;

public sealed class LuaAdapterTests
{
    private static EventContext Event(ushort id) => new(new PlayerId(id), false, new EventCancellation(), default);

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
        var env = lua.CreateEnvironment();
        var source = new Source();
        env["adapter"] = new LuaObject(source);
        env["direct"] = source;
        env["context"] = LuaValues.ToLua(Event(7), typeof(EventContext));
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
        var count = (Func<EventContext, int>)LuaDelegates.Create(typeof(Func<EventContext, int>), callback);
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
        mod.Globals["source"] = new LuaObject(source, mod);
        mod.RunForTests("""
            hits = {}
            stop = source:Changed(function(id)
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
        var env = lua.CreateEnvironment();
        env["adapter"] = new LuaObject(new Source());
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
