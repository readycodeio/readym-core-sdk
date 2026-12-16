using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Api.Mapping;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// The runtime pieces behind a chunk view made over one component where it lies in memory.
/// </summary>
public class ViewFromComponentTests
{
    private struct Pair
    {
        public int Left;
        public float Right;
    }

    [Fact]
    public void A_chunk_of_one_reads_the_component_it_was_made_over()
    {
        var pair = new Pair { Left = 7, Right = 2.5f };

        var chunk = ComponentChunk.Of(ref pair);

        Assert.Equal(7, chunk.As<Pair>(0).Left);
        Assert.Equal(2.5f, chunk.As<Pair>(0).Right);
    }

    [Fact]
    public void A_chunk_of_one_writes_through_to_the_component()
    {
        var pair = new Pair { Left = 1, Right = 1f };

        var chunk = ComponentChunk.Of(ref pair);
        chunk.As<Pair>(0).Left = 9;
        chunk.As<Pair>(0).Right = 4f;

        Assert.Equal(9, pair.Left);
        Assert.Equal(4f, pair.Right);
    }
}

/// <summary>
/// A shape's view made over a component the caller already holds, where it lies in the store.
/// </summary>
public class ViewFromComponentBehaviourTests : ClientSdkTest
{
    private Entity EntityOf<T>(T shape) where T : struct, IArchetypeQueryable
        => Store.GetEntityByRawEntity(EntityHandle.Of(shape).RawEntity);

    /// <summary>A handle of this client's world, which is all a view takes from it.</summary>
    private static EntityHandle WorldOf<T>(T shape) where T : struct, IArchetypeQueryable
        => EntityHandle.Of(shape);

    [Fact]
    public void A_read_through_AsView_returns_what_the_component_holds()
    {
        var monster = SpawnMonster(hp: 33f, maxHp: 80f);
        var entity = EntityOf(monster);

        var view = entity.GetComponent<HealthComponent>().AsView(in entity, WorldOf(monster));

        Assert.Equal(33f, view.Hp);
        Assert.Equal(80f, view.MaxHp);
    }

    [Fact]
    public void A_write_through_AsView_changes_the_component()
    {
        var monster = SpawnMonster(hp: 33f);
        var entity = EntityOf(monster);

        var view = entity.GetComponent<HealthComponent>().AsView(in entity, WorldOf(monster));
        view.Hp = 5f;

        Assert.Equal(5f, monster.Hp);
        Assert.Equal(5f, view.Hp);
    }

    [Fact]
    public void A_write_through_AsView_marks_a_replicated_component_dirty()
    {
        var rig = Entities.Create<Rig>();
        var entity = EntityOf(rig);

        entity.GetComponent<TelemetryComponent>().ClearDirty();
        Assert.False(entity.GetComponent<TelemetryComponent>().IsDirty);

        var view = entity.GetComponent<TelemetryComponent>().AsView(in entity, WorldOf(rig));
        view.Ticks = 9;

        Assert.True(entity.GetComponent<TelemetryComponent>().IsDirty);
        Assert.Equal(9, rig.Ticks);
    }

    [Fact]
    public void Of_is_the_same_view_as_AsView()
    {
        var monster = SpawnMonster(hp: 21f, maxHp: 40f);
        var entity = EntityOf(monster);

        var made = HealthView.Of(ref entity.GetComponent<HealthComponent>(), in entity.RawEntity, WorldOf(monster));
        var extended = entity.GetComponent<HealthComponent>().AsView(in entity, WorldOf(monster));

        Assert.Equal(21f, made.Hp);
        Assert.Equal(extended.Hp, made.Hp);
        Assert.Equal(extended.MaxHp, made.MaxHp);
        Assert.Equal(extended.Handle, made.Handle);
    }

    [Fact]
    public void A_view_over_several_components_reads_each_where_it_lies()
    {
        var chest = SpawnChest(gold: 7, hp: 15f);
        var entity = EntityOf(chest);

        var view = ChestView.Of(
            ref entity.GetComponent<ChestComponent>(),
            ref entity.GetComponent<HealthComponent>(),
            ref entity.GetComponent<PlacementComponent>(),
            in entity.RawEntity,
            WorldOf(chest));

        Assert.Equal(7, view.Gold);
        Assert.Equal(15f, view.Hp);

        view.Hp = 3f;

        Assert.Equal(3f, chest.Hp);
    }

    [Fact]
    public void A_write_through_a_view_made_in_a_static_lambda_with_a_context_lands_on_the_component()
    {
        var monster = SpawnMonster(hp: 33f);
        var other = SpawnMonster(hp: 44f);
        var context = new Pass(WorldOf(monster));

        Store.Query<HealthComponent>().ForEachEntity(static (ref HealthComponent component, Entity entity, Pass context) =>
        {
            var view = component.AsView(entity, context.World);
            view.Hp = view.Hp + 1f;
            context.Seen++;
        }, context);

        Assert.Equal(34f, monster.Hp);
        Assert.Equal(45f, other.Hp);
        Assert.Equal(2, context.Seen);
    }

    [Fact]
    public void The_context_reaches_every_call_in_order_for_one_component()
    {
        SpawnMonster(hp: 1f);
        SpawnMonster(hp: 2f);
        SpawnMonster(hp: 3f);
        var log = new List<(float Hp, int Tag)>();

        Store.Query<HealthComponent>().ForEachEntity(static (ref HealthComponent component, Entity entity, (List<(float Hp, int Tag)> Log, int Tag) context) =>
        {
            context.Log.Add((component.hp, context.Tag));
        }, (log, 5));

        Assert.Equal([(1f, 5), (2f, 5), (3f, 5)], log);
    }

    [Fact]
    public void The_context_reaches_every_call_in_order_for_two_components()
    {
        SpawnMonster(hp: 1f, x: 10f);
        SpawnMonster(hp: 2f, x: 20f);
        var log = new List<(float Hp, float X, string Tag)>();

        Store.Query<HealthComponent, PlacementComponent>().ForEachEntity(static (ref HealthComponent health, ref PlacementComponent placement, Entity entity, (List<(float Hp, float X, string Tag)> Log, string Tag) context) =>
        {
            context.Log.Add((health.hp, placement.x, context.Tag));
        }, (log, "ctx"));

        Assert.Equal([(1f, 10f, "ctx"), (2f, 20f, "ctx")], log);
    }

    [Fact]
    public void A_static_lambda_runs_with_this_as_the_context()
    {
        SpawnMonster(hp: 1f);
        SpawnMonster(hp: 2f);

        Assert.Equal(2, new Counter().Run(Store));
    }

    private sealed class Counter
    {
        private int _count;

        public int Run(EntityStore store)
        {
            store.Query<HealthComponent>().ForEachEntity(static (ref HealthComponent component, Entity entity, Counter self) => self._count++, this);
            return _count;
        }
    }

    [Fact]
    public void A_replicated_write_in_a_static_lambda_goes_to_the_entity_passed_not_the_one_the_world_names()
    {
        var first = Entities.Create<Rig>();
        var second = Entities.Create<Rig>();
        var firstEntity = EntityOf(first);
        var secondEntity = EntityOf(second);

        firstEntity.GetComponent<TelemetryComponent>().ClearDirty();
        secondEntity.GetComponent<TelemetryComponent>().ClearDirty();

        var target = new Target(WorldOf(first), secondEntity.Id);

        Store.Query<TelemetryComponent>().ForEachEntity(static (ref TelemetryComponent component, Entity entity, Target target) =>
        {
            if (entity.Id == target.Id)
                component.AsView(entity, target.World).Ticks = 9;
        }, target);

        Assert.Equal(9, secondEntity.GetComponent<TelemetryComponent>().ticks);
        Assert.True(secondEntity.GetComponent<TelemetryComponent>().IsDirty);
        Assert.Equal(0, firstEntity.GetComponent<TelemetryComponent>().ticks);
        Assert.False(firstEntity.GetComponent<TelemetryComponent>().IsDirty);
    }

    private sealed record Target(EntityHandle World, int Id);

    private sealed class Pass(EntityHandle world)
    {
        public EntityHandle World { get; } = world;

        public int Seen { get; set; }
    }

    [Fact]
    public void Handle_and_Keep_name_the_entity_that_was_passed()
    {
        var monster = SpawnMonster(hp: 8f);
        var other = SpawnMonster(hp: 9f);
        var entity = EntityOf(monster);

        var view = entity.GetComponent<HealthComponent>().AsView(in entity, WorldOf(other));

        Assert.Equal(EntityHandle.Of(monster), view.Handle);
        Assert.NotEqual(EntityHandle.Of(other), view.Handle);
        Assert.Equal(EntityHandle.Of(monster), EntityHandle.Of(view.Keep()));
    }
}

/// <summary>
/// A write through a view made in place goes to the same policy as a write through the shape: the API is the one
/// of the handle that was passed, and the entity is the one that was passed.
/// </summary>
public class ViewWritePolicyTests : IDisposable
{
    private readonly EntityStore _store = new();

    // The IArchetypeNames every entity api here asks, over the same entities
    private readonly ReadyM.Api.ECS.Worlds.ArchetypeRegistry _archetypes;

    public ViewWritePolicyTests() => _archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(_store, NullLogger.Instance, [], []);

    public void Dispose() => _archetypes.Dispose();

    private (Entity Entity, EntityHandle World) Install(bool gameCopiesIn)
    {
        var policy = new Policy { GameCopiesIn = gameCopiesIn };
        var api = new ClientEntityApi(
            _store,
            NullLogger<ClientEntityApi>.Instance,
            _archetypes,
            _archetypes,
            new Lazy<IMappingPolicyDirectory>(() => new Directory(policy)));

        var entity = _store.CreateEntity(new TelemetryComponent());

        return (entity, new EntityHandle(entity.RawEntity, api));
    }

    [Fact]
    public void A_write_through_the_view_is_refused_where_the_policy_refuses_it()
    {
        var (entity, world) = Install(gameCopiesIn: false);

        entity.GetComponent<TelemetryComponent>().ClearDirty();

        entity.GetComponent<TelemetryComponent>().AsView(in entity, world).Ticks = 9;

        Assert.Equal(0, entity.GetComponent<TelemetryComponent>().ticks);
        Assert.False(entity.GetComponent<TelemetryComponent>().IsDirty);
    }

    [Fact]
    public void A_write_through_the_view_lands_where_the_policy_allows_it()
    {
        var (entity, world) = Install(gameCopiesIn: true);

        entity.GetComponent<TelemetryComponent>().ClearDirty();

        entity.GetComponent<TelemetryComponent>().AsView(in entity, world).Ticks = 9;

        Assert.Equal(9, entity.GetComponent<TelemetryComponent>().ticks);
        Assert.True(entity.GetComponent<TelemetryComponent>().IsDirty);
    }
}
