using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Client;

/// <summary>A stored entity to its network id and back, on the side that holds the world.</summary>
public sealed class NetworkedEntityLookupTests : IDisposable
{
    private static readonly NetworkId Id = new(new PlayerId(7), 3);

    private readonly EntityStore _world = new();
    private readonly ArchetypeRegistry _archetypes;
    private readonly NetworkedEntityManager _manager;

    public NetworkedEntityLookupTests()
    {
        _archetypes = new ArchetypeRegistry(_world, new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);
        _archetypes.SetThread(Thread.CurrentThread);
        _manager = new NetworkedEntityManager(_archetypes, _world, new LocalPlayer(), new FailOnErrorLogger());
    }

    public void Dispose()
    {
        _manager.Dispose();
        _archetypes.Dispose();
    }

    private Entity Networked(NetworkId id) => _world.CreateEntity(new MetadataComponent(id, default, id.Creator));

    [Fact]
    public void An_entity_and_its_network_id_lead_to_each_other()
    {
        var entity = Networked(Id);

        Assert.Equal(Id, _manager.GetNetworkId(entity.RawEntity));
        Assert.True(_manager.TryGetEntity(Id, out var found));
        Assert.Equal(entity.RawEntity, found);
    }

    [Fact]
    public void None_has_no_network_id()
        => Assert.Equal(default, _manager.GetNetworkId(default));

    [Fact]
    public void An_entity_that_is_not_networked_has_no_network_id()
        => Assert.Equal(default, _manager.GetNetworkId(_world.CreateEntity().RawEntity));

    [Fact]
    public void A_deleted_entity_has_no_network_id_and_is_not_found()
    {
        var entity = Networked(Id);
        var stored = entity.RawEntity;
        entity.DeleteEntity();

        Assert.Equal(default, _manager.GetNetworkId(stored));
        Assert.False(_manager.TryGetEntity(Id, out var found));
        Assert.Equal(default, found);
    }

    /// <summary>The world hands a freed id out again, so only the revision tells the two entities apart.</summary>
    [Fact]
    public void A_deleted_entity_is_not_the_one_that_got_its_id()
    {
        var entity = Networked(Id);
        var stored = entity.RawEntity;
        entity.DeleteEntity();
        var next = Networked(new NetworkId(new PlayerId(7), 4));

        Assert.Equal(stored.Id, next.Id);
        Assert.Equal(default, _manager.GetNetworkId(stored));
    }

    private sealed class LocalPlayer : IPlayerIdProvider
    {
        public PlayerId? PlayerId { get; } = new(7);
    }
}
