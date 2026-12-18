using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server;
using ReadyM.SDK.Tests.Client.Fixtures;
using IComponent = Friflo.Engine.ECS.IComponent;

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

    public HostBuiltEntityTests() => _archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(_store, NullLogger.Instance, [], []);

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

    // What the host's post-create callback runs, over Stamped's create handler
    private ExtensionNativeInit PostCreate(IEntityApi api)
        => new(api, new EntityHandlerRegistry([new Stamped.OnCreatedRegistration()], [], []), new Components(_store));

    private static T Shaped<T>(Entity entity, IEntityApi api) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(entity.RawEntity, api) };

    [Fact]
    public void A_host_built_entity_runs_what_its_shapes_asked_for()
    {
        var api = new ClientEntityApi(_store, NullLogger<ClientEntityApi>.Instance, _archetypes, _archetypes);
        var entity = _store.CreateEntity(new StampedComponent());

        PostCreate(api).Run(entity.RawEntity, local: true);

        Assert.Equal(7, Shaped<Stamped>(entity, api).Mark);
    }

    /// <summary>
    /// An entity that arrived from elsewhere was authored there, so its defaults are not ours to set.
    /// </summary>
    [Fact]
    public void One_that_arrived_from_elsewhere_is_left_alone()
    {
        var api = new ClientEntityApi(_store, NullLogger<ClientEntityApi>.Instance, _archetypes, _archetypes);
        var entity = _store.CreateEntity(new StampedComponent());

        PostCreate(api).Run(entity.RawEntity, local: false);

        Assert.Equal(0, Shaped<Stamped>(entity, api).Mark);
    }

    /// <summary>It carries none of the shapes that asked for anything, so nothing runs and nothing throws.</summary>
    [Fact]
    public void One_carrying_nothing_a_mod_declared_is_left_alone()
    {
        var api = new ClientEntityApi(_store, NullLogger<ClientEntityApi>.Instance, _archetypes, _archetypes);
        var entity = _store.CreateEntity(new ChestComponent());

        PostCreate(api).Run(entity.RawEntity, local: true);

        Assert.Equal(0, Shaped<Chest>(entity, api).Gold);
    }
}
