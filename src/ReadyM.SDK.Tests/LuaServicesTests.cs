using Neo.IronLua;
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

    [Fact]
    public void Service_aliases_return_the_same_instance_and_there_is_no_second_lookup_API()
    {
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        Assert.Null(mod.Globals.GetMemberValue("inject", rawGet: true));
        var values = mod.RunForTests("""
            local token = Entities
            local function resolve(key) return services[key] end
            return services[Entities], services[token], resolve(Entities)
            """);
        Assert.Equal(3, values.Count);
        Assert.All(values.Values, value => Assert.Same(Entities, value));
    }

    [Fact]
    public void Script_services_use_the_same_lookup_and_can_be_switched_by_instance()
    {
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        var values = mod.RunForTests("""
            local clock = Service("Clock")
            local control = services[Services]
            control:Disable(clock)
            return services[clock], clock, control:IsEnabled(clock)
            """);
        Assert.Same(values[1], values[0]);
        Assert.True((bool)values[2]); // Requests take effect at the next switch phase.
    }

    public sealed class Region(Server.Fixtures.TestArea area)
    {
        public Server.Fixtures.TestArea Area => area;
        public List<Server.Fixtures.TestArea> Areas { get; } = [area];
    }

    [Fact]
    public void Callback_shapes_remain_typed_across_scope_conversion_lists_and_entity_calls()
    {
        var area = Spawn<Server.Fixtures.TestArea>();
        area.AreaId = 1;
        Entities.Create<Server.Fixtures.Adventurer>(area);
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        var function = mod.RunForTests("""
            local entities = services[Entities]
            return function(context)
                local seen = { [context.Area] = true }
                local count = 0
                for row in entities.Query[Adventurer]:InScope(context.Area) do count = count + 1 end
                assert(seen[context.Area] and seen[context.Areas[0]])
                assert(not entities:IsResident(context.Area))
                return count
            end
            """)[0];
        var visit = (Func<Region, int>)mod.Bindings.Create(typeof(Func<Region, int>), function);
        Assert.Equal(1, visit(new Region(area)));
    }

    [Fact]
    public void Shapes_from_lifecycle_callbacks_are_the_same_keys_as_entities_from_a_walk()
    {
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        mod.RunForTests("""
            seen = {}
            entityEvents.OnCreated[Adventurer](function(player) seen[player] = true end)
            """);
        Entities.Create<Server.Fixtures.Adventurer>();
        var result = mod.RunForTests("""
            assert(next(seen) ~= nil)
            for player in services[Entities].Query[Adventurer]:Entities() do return seen[player] end
            """);
        Assert.True(Assert.IsType<bool>(result[0]));
    }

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
        var visit = (Func<Encounter?, int>)mod.Bindings.Create(typeof(Func<Encounter, int>), function);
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
    public void Server_scopes_and_dimensions_expose_views_and_an_explicit_entity_walk()
    {
        var north = Spawn<Server.Fixtures.TestArea>();
        north.AreaId = 1;
        var south = Spawn<Server.Fixtures.TestArea>();
        south.AreaId = 2;
        var player = Entities.Create<Server.Fixtures.Adventurer>(north);
        var other = Entities.Create<Server.Fixtures.Adventurer>(south);
        var dimension = new DimensionId(1);
        Relay.SetDimension(IdentityOf(north), dimension);
        Relay.SetDimension(IdentityOf(player), dimension);
        Relay.SetDimension(IdentityOf(south), DimensionId.Main);
        Relay.SetDimension(IdentityOf(other), DimensionId.Main);
        using var mod = ServiceLookup.Start(Container, Entities, "server");
        mod.Globals["area"] = LuaArgument.ByValue((Scope)north).Value;
        mod.Globals["instance"] = LuaArgument.ByValue(dimension).Value;

        var result = mod.RunForTests("""
            local entities = services[Entities]
            local scope : ReadyM.SDK.Archetypes.Scope = area
            local dimension : ReadyM.Api.Idents.DimensionId = instance
            local query = entities.Query[Adventurer]:InScope(scope)
            local kept, wrapped
            for row in query do
                row.Gold = row.Gold + 1
                kept = row:Keep()
            end
            for row in query:Entities() do wrapped = row end

            -- This combination has no generated C# extension.
            for row, speed, wealth in entities.Query[Adventurer, Speed, Wealth]:InDimension(dimension) do
                wealth.Gold = wealth.Gold + 2
                speed.Pace = row.Gold
            end
            return kept, wrapped
            """);

        Assert.Equal(2, result.Count);
        foreach (var value in result.Values)
            Assert.Equal(EntityHandle.Of(player), EntityHandle.Of(Assert.IsType<Server.Fixtures.Adventurer>(value)));
        Assert.Equal(3, player.Gold);
        Assert.Equal(3, player.Pace);
        Assert.Equal(0, other.Gold);
        Assert.Equal(0, other.Pace);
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

    public sealed class Region(ReadyM.SDK.Client.Entities.ScopedQuery<Client.Fixtures.Monster> monsters)
    {
        public ReadyM.SDK.Client.Entities.ScopedQuery<Client.Fixtures.Monster> Monsters => monsters;
    }

    [Fact]
    public void A_reflected_scoped_query_is_a_typed_query_and_not_an_entity_list()
    {
        var north = Entities.Create<Client.Fixtures.TestArea>();
        var monster = Entities.Create<Client.Fixtures.Monster>(north);
        var region = new Region(Entities.Query<Client.Fixtures.Monster>().InScope(north));
        using var mod = ServiceLookup.Start(Container, Entities, "client");
        mod.Globals["region"] = new LuaObject(mod.Bindings, region);
        var result = mod.RunForTests("""
            local query : ReadyM.SDK.Client.Entities.ScopedQuery[ReadyM.SDK.Tests.Client.Fixtures.Monster] = region.Monsters
            local kept
            for view in query do
                view.Level = 13
                kept = view:Keep()
            end
            return kept
            """);

        Assert.Equal(13, monster.Level);
        Assert.Equal(EntityHandle.Of(monster), EntityHandle.Of(Assert.IsType<Client.Fixtures.Monster>(result[0])));
    }

    [Fact]
    public void Client_repeats_a_scoped_query_by_view_and_by_entity()
    {
        var north = Entities.Create<Client.Fixtures.TestArea>();
        north.AreaId = 1;
        var south = Entities.Create<Client.Fixtures.TestArea>();
        south.AreaId = 2;
        var first = Entities.Create<Client.Fixtures.Monster>(north);
        var second = Entities.Create<Client.Fixtures.Monster>(north);
        var other = Entities.Create<Client.Fixtures.Monster>(south);
        first.Level = 5;
        second.Level = 10;
        using var mod = ServiceLookup.Start(Container, Entities, "client");
        mod.Globals["area"] = LuaArgument.ByValue((Scope)north).Value;

        var result = mod.RunForTests("""
            local entities = services[Entities]
            local scope : ReadyM.SDK.Archetypes.Scope = area
            local query = entities.Query[Monster]:InScope(scope)
            local saved, count = {}, 0
            for i = 1, 2 do
                for view in query do
                    view.Level = view.Level + 1
                    saved[view:Keep()] = true
                end
                for row in query:Entities() do
                    assert(saved[row])
                    count = count + 1
                end
            end

            -- This combination has no generated C# extension.
            for row, health, placement in entities.Query[Monster, Health, Placement]:InScope(scope) do
                health.Hp = row.Level
                placement.X = health.Hp + 1
            end
            return count
            """);

        Assert.Equal(4, Convert.ToInt32(Assert.Single(result.Values)));
        Assert.Equal(7, first.Level);
        Assert.Equal(7, first.Hp);
        Assert.Equal(8, first.X);
        Assert.Equal(12, second.Level);
        Assert.Equal(12, second.Hp);
        Assert.Equal(13, second.X);
        Assert.Equal(0, other.Level);
        Assert.Equal(0, other.X);
    }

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
            new LuaTypes([typeof(T).Assembly, typeof(IServices).Assembly, typeof(ServiceLookup).Assembly]), new FailOnErrorLogger(), client: side == "client");
        mod.Bindings.AddFrom([typeof(ServiceLookup).Assembly]);
        mod.Start(services, side);
        return mod;
    }

    public static void Verify<T>(IDependencyResolver services, T entities, string side) where T : class, IEntitiesBase
    {
        using var mod = new LuaMod("Services", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(T).Assembly, typeof(IServices).Assembly]), new FailOnErrorLogger(), client: side == "client");
        mod.Bindings.AddFrom([typeof(ServiceLookup).Assembly]);
        mod.Start(services, side);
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
