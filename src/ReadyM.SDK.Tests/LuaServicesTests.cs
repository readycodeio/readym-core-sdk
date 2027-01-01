using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.Server;

namespace ReadyM.SDK.Tests;

public sealed class ServerLuaServicesTests : ServerSdkTest
{
    [Fact]
    public void Server_resolves_the_server_contract() => ServiceLookup.Verify(Container, Entities, "server");

    public sealed class Encounter(Server.Fixtures.Adventurer player)
    {
        public Server.Fixtures.Adventurer Player { get; } = player;
    }

    [Fact]
    public void Callback_contexts_retain_their_identity_and_expose_nested_entities()
    {
        var player = Spawn<Server.Fixtures.Adventurer>();
        player.Gold = 7;
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        var function = mod.RunForTests("""
            local seen = {}
            return function(context)
                if context == nil then return -1 end
                local row = context.Player
                row.Gold = row.Gold + 1
                seen[context] = (seen[context] or 0) + 1
                return seen[context]
            end
            """)[0];
        var visit = (Func<Encounter?, int>)LuaDelegates.Create(typeof(Func<Encounter, int>), function);
        var encounter = new Encounter(player);
        Assert.Equal(1, visit(encounter));
        Assert.Equal(1, visit(new Encounter(player)));
        Assert.Equal(2, visit(encounter));
        Assert.Equal(-1, visit(null));
        Assert.Equal(10, player.Gold);
    }

    [Fact]
    public void Script_services_can_accumulate_frame_time_and_compare_ticks()
    {
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        var clock = (LuaService)mod.RunForTests("""
            Clock = Service("Clock")
            function Clock:Start() self.Elapsed = 0 end
            function Clock:Update(time)
                self.Ticks = cast(long, time.Ticks) + 1
                self.Elapsed = self.Elapsed + time.DeltaTime
            end
            return Clock
            """)[0];
        clock.Start();
        clock.Update(new UpdateTime(0.25f, 1, 0));
        clock.Update(new UpdateTime(0.25f, 1.25f, 1));
        var result = mod.RunForTests("return Clock.Ticks > 0, Clock.Elapsed > 0, Clock.Ticks, Clock.Elapsed");
        Assert.True((bool)result[0]);
        Assert.True((bool)result[1]);
        Assert.Equal(2, Convert.ToInt32(result[2]));
        Assert.Equal(0.5, Convert.ToDouble(result[3]));
    }

    [Fact]
    public void Server_walks_a_saved_query_and_a_combination_only_requested_in_Lua()
    {
        var player = Spawn<Server.Fixtures.Adventurer>();
        player.Gold = 7;
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        Relay.ResetCounters();
        var result = mod.RunForTests("""
            local entities = services[Entities]
            local query = entities.Query[Adventurer]
            for row in query do row.Gold = row.Gold + 1 end
            for row, named in entities.Query[Adventurer, Named] do
                named.Label = "active"
                return row.Gold
            end
            """);
        Assert.Equal(2, Relay.QueryCalls);
        Assert.Equal(0, Relay.SlotCalls);
        Assert.Equal(8, Convert.ToInt32(Assert.Single(result.Values)));
        Assert.Equal("active", player.Label);
    }
}

public sealed class ClientLuaServicesTests : ClientSdkTest
{
    [Fact]
    public void Client_resolves_the_client_contract() => ServiceLookup.Verify(Container, Entities, "client");

    [Fact]
    public void Client_walks_a_saved_query_and_deconstructs_an_entity_walk()
    {
        var monster = SpawnMonster(level: 5);
        using var mod = ServiceLookup.Start(Container, Entities, "client");
        var result = mod.RunForTests("""
            local entities = services[Entities]
            local query = entities:Query[Monster]()
            for row in query do row.Level = row.Level + 1 end
            local walk = entities.Query[Monster, Health]:Entities()
            for row, health in walk do return row.Level, health.Hp end
            """);
        Assert.Equal(6, monster.Level);
        Assert.Equal(2, result.Count);
        Assert.Equal(6, Convert.ToInt32(result[0]));
        Assert.Equal(50f, Convert.ToSingle(result[1]));
    }
}

internal static class ServiceLookup
{
    internal static LuaMod Start<T>(IDependencyResolver services, T entities, string side) where T : class, IEntitiesBase
    {
        var mod = new LuaMod("Queries", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(T).Assembly, typeof(ServiceLookup).Assembly]), new FailOnErrorLogger(), client: side == "client");
        mod.Start(services, new Adapter(entities), side);
        return mod;
    }

    private sealed class Adapter(IEntitiesBase entities) : ILuaEntities
    {
        public IEntitiesBase Base => entities;
        public List<object> Query<T>(Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable
            => throw new InvalidOperationException("Resolving a service must not run a query.");
    }

    public static void Verify<T>(IDependencyResolver services, T entities, string side) where T : class, IEntitiesBase
    {
        using var mod = new LuaMod("Services", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(T).Assembly, typeof(IServices).Assembly]), new FailOnErrorLogger(), client: side == "client");
        mod.Start(services, new Adapter(entities), side);
        var result = mod.RunForTests("""
            local entities = services[Entities]
            return entities, services[Entities](), services[Services]
            """);
        Assert.Equal(3, result.Count);
        Assert.Same(entities, result[0]);
        Assert.Same(entities, result[1]);
        Assert.Same(services.Resolve<IServices>(), result[2]);

        // A Lua variable holding a type token is still an ordinary table key.
        mod.RunForTests("Alias = Entities");
        Assert.Equal("ordinary", mod.RunForTests("""
            services = { [Alias] = "ordinary" }
            return services[Alias]
            """)[0]);
    }
}
