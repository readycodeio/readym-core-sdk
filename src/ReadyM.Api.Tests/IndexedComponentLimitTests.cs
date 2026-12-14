using System.Reflection;
using Friflo.Engine.ECS;

namespace ReadyM.Api.Tests;

/// <summary>
/// An entity store keeps, per entity, which indexes hold it and which link components point at it, so a delete cleans
/// up only those. That record must cover every component the schema can hold, not the first 32. The probe components
/// below are numerous enough that most of them sit above struct index 31 in this assembly's schema.
/// </summary>
public class IndexedComponentLimitTests
{
    private static readonly Type[] ValueProbes = ProbesOf(typeof(IValueProbe));
    private static readonly Type[] LinkProbes = ProbesOf(typeof(ILinkProbe));

    [Fact]
    public void TheProbesReachPastTheFirstWordOfTheComponentSet()
    {
        var schema = EntityStore.GetEntitySchema();
        var indexes = ValueProbes.Concat(LinkProbes).Select(t => schema.ComponentTypeByType[t].StructIndex).ToArray();

        Assert.Contains(indexes, i => i == 31);
        Assert.Contains(indexes, i => i is >= 32 and < 64);
        Assert.Contains(indexes, i => i >= 64);
    }

    // The masks live beside the node, not in it: a node is read on almost every access to an entity.
    [Fact]
    public void AnEntityNodeIsSixteenBytes()
    {
        var node = typeof(EntityStore).Assembly.GetType("Friflo.Engine.ECS.EntityNode", throwOnError: true)!;
        var size = typeof(System.Runtime.CompilerServices.Unsafe).GetMethod(nameof(System.Runtime.CompilerServices.Unsafe.SizeOf))!
            .MakeGenericMethod(node).Invoke(null, null);

        Assert.Equal(16, size);
    }

    [Fact]
    public void DeletingAnEntityTakesItOutOfEveryIndexItIsIn()
    {
        foreach (var probe in ValueProbes) Run(nameof(DeleteLeavesTheOtherEntity), probe);
    }

    [Fact]
    public void DeletingAnEntityInEveryIndexAtOnceEmptiesThemAll()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity();
        foreach (var probe in ValueProbes) Run(nameof(AddValue), probe, entity, 7);

        entity.DeleteEntity();

        foreach (var probe in ValueProbes) Assert.Equal(0, (int)Run(nameof(CountOf), probe, store, 7)!);
    }

    [Fact]
    public void AnEntityInOneIndexIsNotLookedUpInTheOthersWhenDeleted()
    {
        // Each probe alone on an entity: a delete that visits an index the entity is not in throws.
        var store = new EntityStore();
        foreach (var probe in ValueProbes)
        {
            var entity = store.CreateEntity();
            Run(nameof(AddValue), probe, entity, 3);
            entity.DeleteEntity();
            Assert.Equal(0, (int)Run(nameof(CountOf), probe, store, 3)!);
        }
    }

    [Fact]
    public void DeletingALinkedEntityRemovesEveryLinkToIt()
    {
        var store = new EntityStore();
        var target = store.CreateEntity();
        var source = store.CreateEntity();
        foreach (var probe in LinkProbes) Run(nameof(AddLink), probe, source, target);
        foreach (var probe in LinkProbes) Assert.Equal(1, (int)Run(nameof(IncomingOf), probe, target)!);

        target.DeleteEntity();

        foreach (var probe in LinkProbes) Assert.False((bool)Run(nameof(Has), probe, source)!, probe.Name);
    }

    [Fact]
    public void RemovingTheLastLinkOfAKindLeavesTheOthers()
    {
        var store = new EntityStore();
        var target = store.CreateEntity();
        var source = store.CreateEntity();
        foreach (var probe in LinkProbes) Run(nameof(AddLink), probe, source, target);

        Run(nameof(Remove), LinkProbes[^1], source);
        target.DeleteEntity();

        foreach (var probe in LinkProbes) Assert.False((bool)Run(nameof(Has), probe, source)!, probe.Name);
    }

    // The paths below decide per call whether any index needs updating. Each is run with two probes past struct
    // index 63, where a check of the first 64 component bits sees nothing.
    [Fact]
    public void TheTwoProbesUsedBelowArePastTheFirstSixtyFourComponents()
    {
        var schema = EntityStore.GetEntitySchema();
        Assert.True(schema.ComponentTypeByType[typeof(LimitValue38)].StructIndex >= 64);
        Assert.True(schema.ComponentTypeByType[typeof(LimitValue39)].StructIndex >= 64);
    }

    [Fact]
    public void AnEntityCreatedWithItsComponentsIsIndexed()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity(new LimitValue38 { Value = 1 }, new LimitValue39 { Value = 2 });

        Assert.Equal(1, CountOf<LimitValue38>(store, 1));
        Assert.Equal(1, CountOf<LimitValue39>(store, 2));
        entity.DeleteEntity();
        Assert.Equal(0, CountOf<LimitValue38>(store, 1));
        Assert.Equal(0, CountOf<LimitValue39>(store, 2));
    }

    [Fact]
    public void ComponentsAddedSetAndRemovedTogetherAreIndexed()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity();

        entity.Add(new LimitValue38 { Value = 1 }, new LimitValue39 { Value = 2 });
        Assert.Equal(1, CountOf<LimitValue38>(store, 1));
        Assert.Equal(1, CountOf<LimitValue39>(store, 2));

        entity.Set(new LimitValue38 { Value = 5 }, new LimitValue39 { Value = 6 });
        Assert.Equal(0, CountOf<LimitValue38>(store, 1));
        Assert.Equal(1, CountOf<LimitValue38>(store, 5));
        Assert.Equal(1, CountOf<LimitValue39>(store, 6));

        entity.Remove<LimitValue38, LimitValue39>();
        Assert.Equal(0, CountOf<LimitValue38>(store, 5));
        Assert.Equal(0, CountOf<LimitValue39>(store, 6));
    }

    [Fact]
    public void ABatchOnAnEntityIsIndexed()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity();

        entity.Batch().Add(new LimitValue38 { Value = 1 }).Add(new LimitValue39 { Value = 2 }).Apply();
        Assert.Equal(1, CountOf<LimitValue38>(store, 1));
        Assert.Equal(1, CountOf<LimitValue39>(store, 2));

        entity.Batch().Remove<LimitValue38>().Apply();
        Assert.Equal(0, CountOf<LimitValue38>(store, 1));
        Assert.Equal(1, CountOf<LimitValue39>(store, 2));
    }

    [Fact]
    public void AnEntityCreatedByABatchIsIndexed()
    {
        var store = new EntityStore();

        store.Batch().Add(new LimitValue38 { Value = 1 }).CreateEntity();

        Assert.Equal(1, CountOf<LimitValue38>(store, 1));
    }

    [Fact]
    public void ACommandBufferIsIndexed()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity();
        var commands = store.GetCommandBuffer();
        commands.ReuseBuffer = true;

        commands.AddComponent(entity.Id, new LimitValue38 { Value = 1 });
        commands.Playback();
        Assert.Equal(1, CountOf<LimitValue38>(store, 1));

        commands.SetComponent(entity.Id, new LimitValue38 { Value = 4 });
        commands.Playback();
        Assert.Equal(0, CountOf<LimitValue38>(store, 1));
        Assert.Equal(1, CountOf<LimitValue38>(store, 4));

        commands.RemoveComponent<LimitValue38>(entity.Id);
        commands.Playback();
        Assert.Equal(0, CountOf<LimitValue38>(store, 4));
    }

    [Fact]
    public void ACloneAndACopyAreIndexed()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity(new LimitValue38 { Value = 1 });

        var clone = store.CloneEntity(entity);
        Assert.Equal(2, CountOf<LimitValue38>(store, 1));

        // The target already has the component with another value, and one the source lacks.
        var target = store.CreateEntity(new LimitValue38 { Value = 9 }, new LimitValue39 { Value = 2 });
        entity.CopyEntity(target);
        Assert.Equal(3, CountOf<LimitValue38>(store, 1));
        Assert.Equal(0, CountOf<LimitValue38>(store, 9));
        Assert.Equal(0, CountOf<LimitValue39>(store, 2));

        clone.DeleteEntity();
        Assert.Equal(2, CountOf<LimitValue38>(store, 1));
    }

    private static void DeleteLeavesTheOtherEntity<T>() where T : struct, IIndexedComponent<int>, IValueProbe
    {
        var store = new EntityStore();
        var deleted = store.CreateEntity();
        var kept = store.CreateEntity();
        AddValue<T>(deleted, 7);
        AddValue<T>(kept, 7);
        Assert.Equal(2, CountOf<T>(store, 7));

        deleted.DeleteEntity();

        var left = store.ComponentIndex<T, int>()[7];
        Assert.Equal(1, left.Count);
        Assert.Equal(kept.Id, left[0].Id);

        kept.RemoveComponent<T>();
        Assert.Equal(0, CountOf<T>(store, 7));
    }

    private static void AddValue<T>(Entity entity, int value) where T : struct, IIndexedComponent<int>, IValueProbe
    {
        var component = new T();
        component.Set(value);
        entity.AddComponent(component);
    }

    private static int CountOf<T>(EntityStore store, int value) where T : struct, IIndexedComponent<int>, IValueProbe
        => store.ComponentIndex<T, int>()[value].Count;

    private static void AddLink<T>(Entity source, Entity target) where T : struct, ILinkComponent, ILinkProbe
    {
        var component = new T();
        component.Set(target);
        source.AddComponent(component);
    }

    private static int IncomingOf<T>(Entity target) where T : struct, ILinkComponent, ILinkProbe
        => target.GetIncomingLinks<T>().Count;

    private static bool Has<T>(Entity entity) where T : struct, IComponent => entity.HasComponent<T>();

    private static void Remove<T>(Entity entity) where T : struct, IComponent => entity.RemoveComponent<T>();

    private static object? Run(string method, Type probe, params object[] arguments)
    {
        try
        {
            return typeof(IndexedComponentLimitTests).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
                .MakeGenericMethod(probe).Invoke(null, arguments);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            throw new InvalidOperationException($"{method}<{probe.Name}> failed: {e.InnerException.Message}", e.InnerException);
        }
    }

    private static Type[] ProbesOf(Type marker)
        => typeof(IndexedComponentLimitTests).Assembly.GetTypes()
            .Where(t => t.IsValueType && marker.IsAssignableFrom(t)).OrderBy(t => t.Name).ToArray();
}

internal interface IValueProbe { void Set(int value); }

internal interface ILinkProbe { void Set(Entity target); }

internal struct LimitLink00 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink01 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink02 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink03 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink04 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink05 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink06 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink07 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink08 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink09 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink10 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink11 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink12 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink13 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink14 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink15 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink16 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink17 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink18 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink19 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink20 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink21 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink22 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink23 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink24 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink25 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink26 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink27 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink28 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink29 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink30 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink31 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink32 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink33 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink34 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink35 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink36 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink37 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink38 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }
internal struct LimitLink39 : ILinkComponent, ILinkProbe { public Entity Target; public Entity GetIndexedValue() => Target; public void Set(Entity target) => Target = target; }

internal struct LimitValue00 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue01 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue02 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue03 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue04 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue05 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue06 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue07 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue08 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue09 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue10 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue11 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue12 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue13 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue14 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue15 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue16 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue17 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue18 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue19 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue20 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue21 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue22 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue23 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue24 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue25 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue26 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue27 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue28 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue29 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue30 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue31 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue32 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue33 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue34 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue35 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue36 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue37 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue38 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
internal struct LimitValue39 : IIndexedComponent<int>, IValueProbe { public int Value; public int GetIndexedValue() => Value; public void Set(int value) => Value = value; }
