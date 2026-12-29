using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Tests.Client.Fixtures;
using IComponent = Friflo.Engine.ECS.IComponent;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Client.Mapping;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// An entity the host built from one of the game's own archetypes, which never goes through the
/// entity API. The world entity is the one that matters: a mod extends it and expects its defaults.
/// </summary>
public class HostBuiltEntityTests : IDisposable
{
    private readonly EntityStore _store = new();

    // The IArchetypeNames every entity api here asks, over the same entities
    private readonly ReadyM.Api.ECS.Worlds.ArchetypeRegistry _archetypes;

    public HostBuiltEntityTests() => _archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(_store, new FailOnErrorLogger(), [], []);

    public void Dispose() => _archetypes.Dispose();

    /// <summary>
    /// Stands in for the host telling the SDK about an entity it built, which is all it can do: it
    /// knows nothing of the shapes a mod added to that archetype.
    /// </summary>
    private sealed class Components(EntityStore store) : IComponentsById
    {
        public bool Has<T>(int entityId) where T : struct, IComponent
            => store.GetEntityById(entityId).HasComponent<T>();

        public ref T Ref<T>(int entityId) where T : struct, IComponent
            => ref store.GetEntityById(entityId).GetComponent<T>();
    }

    // Records each entity whose StampedComponent it initialized
    private sealed class RecordingNativeInit : NativeInitRegistration
    {
        public readonly List<int> Initialized = [];

        public override Type Component => typeof(StampedComponent);

        public override void Init(in EntityHandle handle) => Initialized.Add(handle.RawEntity.Id);

        public override void InitIfPresent(int entityId, IComponentsById components)
        {
            if (components.Has<StampedComponent>(entityId))
                Initialized.Add(entityId);
        }
    }

    // The server's lifecycle over Stamped's create handler, started
    private ServerEntityLifecycle Lifecycle(ModArchetypeRegistry twin, IEntityApi api, params NativeInitRegistration[] nativeInits)
    {
        var lifecycle = new ServerEntityLifecycle(twin, api,
            new EntityHandlerRegistry([new Stamped.OnCreatedRegistration()], [], nativeInits, new FailOnErrorLogger()), new Components(_store));
        lifecycle.Start();
        return lifecycle;
    }

    // What the host raises through the shapes' twin as it creates an entity
    private static void Raise(ModArchetypeRegistry twin, Entity entity, bool local)
        => Marshal.GetDelegateForFunctionPointer<PostCreateEntityInitDelegate>(twin.CreateNativeBinding().RaiseEntityCreated)(
            entity.RawEntity, local ? (byte)1 : (byte)0);

    private static ModArchetypeRegistry Twin() => new([], new FailOnErrorLogger<ModArchetypeRegistry>());

    private void Created(IEntityApi api, Entity entity, bool local)
    {
        using var twin = Twin();
        using var lifecycle = Lifecycle(twin, api);

        Raise(twin, entity, local);
    }

    private static T Shaped<T>(Entity entity, IEntityApi api) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(entity.RawEntity, api) };

    [Fact]
    public void A_host_built_entity_runs_what_its_shapes_asked_for()
    {
        var api = new ClientEntityApi(_store, new FailOnErrorLogger<ClientEntityApi>(), _archetypes, _archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        var entity = _store.CreateEntity(new StampedComponent());

        Created(api, entity, local: true);

        Assert.Equal(7, Shaped<Stamped>(entity, api).Mark);
    }

    /// <summary>
    /// An entity that arrived from elsewhere was authored there, so its defaults are not ours to set.
    /// </summary>
    [Fact]
    public void One_that_arrived_from_elsewhere_is_left_alone()
    {
        var api = new ClientEntityApi(_store, new FailOnErrorLogger<ClientEntityApi>(), _archetypes, _archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        var entity = _store.CreateEntity(new StampedComponent());

        Created(api, entity, local: false);

        Assert.Equal(0, Shaped<Stamped>(entity, api).Mark);
    }

    /// <summary>It carries none of the shapes that asked for anything, so nothing runs and nothing throws.</summary>
    [Fact]
    public void One_carrying_nothing_a_mod_declared_is_left_alone()
    {
        var api = new ClientEntityApi(_store, new FailOnErrorLogger<ClientEntityApi>(), _archetypes, _archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        var entity = _store.CreateEntity(new ChestComponent());

        Created(api, entity, local: true);

        Assert.Equal(0, Shaped<Chest>(entity, api).Gold);
    }

    [Fact]
    public void One_that_arrived_from_elsewhere_still_runs_its_native_inits()
    {
        var api = new ClientEntityApi(_store, new FailOnErrorLogger<ClientEntityApi>(), _archetypes, _archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        var entity = _store.CreateEntity(new StampedComponent());
        var init = new RecordingNativeInit();
        using var twin = Twin();
        using var lifecycle = Lifecycle(twin, api, init);

        Raise(twin, entity, local: false);

        Assert.Equal([entity.Id], init.Initialized);
        Assert.Equal(0, Shaped<Stamped>(entity, api).Mark);
    }

    [Fact]
    public void A_disposed_lifecycle_runs_nothing_more()
    {
        var api = new ClientEntityApi(_store, new FailOnErrorLogger<ClientEntityApi>(), _archetypes, _archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        var entity = _store.CreateEntity(new StampedComponent());
        var init = new RecordingNativeInit();
        using var twin = Twin();
        var lifecycle = Lifecycle(twin, api, init);
        lifecycle.Dispose();

        Raise(twin, entity, local: true);

        Assert.Empty(init.Initialized);
        Assert.Equal(0, Shaped<Stamped>(entity, api).Mark);
    }
}
