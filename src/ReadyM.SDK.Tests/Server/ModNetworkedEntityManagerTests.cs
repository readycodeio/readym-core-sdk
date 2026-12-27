using Friflo.Engine.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Relay.Server.Sdk.Ecs;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Server;

/// <summary>A stored entity to its network id and back on the managed mod side, which asks the relay for both.</summary>
public sealed class ModNetworkedEntityManagerTests : IDisposable
{
    private static readonly NetworkId Id = new(new PlayerId(7), 3);

    private readonly FakeRelay _relay = new();
    private readonly ModUnifiedComponentQueryEngine _engine;
    private readonly ModNetworkedEntityManager _manager;

    public ModNetworkedEntityManagerTests()
    {
        _relay.RegisterIndexed<MetadataComponent, NetworkId>();
        _engine = _relay.CreateQueryEngine();
        _manager = new ModNetworkedEntityManager(_relay.Components, _engine);
    }

    public void Dispose() => _relay.Dispose();

    // Through the relay's own write, which is what keeps its index
    private unsafe RawEntity Networked(NetworkId id)
    {
        var entity = _relay.Create(typeof(MetadataComponent));
        var metadata = new MetadataComponent(id, default, id.Creator);
        _engine.SetComponent(entity, 1, _relay.ComponentId<MetadataComponent>(), &metadata, sizeof(MetadataComponent));
        return entity;
    }

    [Fact]
    public void An_entity_and_its_network_id_lead_to_each_other()
    {
        var entity = Networked(Id);

        Assert.Equal(Id, _manager.GetNetworkId(entity));
        Assert.True(_manager.TryGetEntity(Id, out var found));
        Assert.Equal(entity, found);
    }

    [Fact]
    public void None_has_no_network_id()
        => Assert.Equal(default, _manager.GetNetworkId(default));

    [Fact]
    public void An_entity_that_is_not_networked_has_no_network_id()
        => Assert.Equal(default, _manager.GetNetworkId(_relay.Create()));

    [Fact]
    public void A_deleted_entity_is_not_the_one_that_got_its_id()
    {
        var stored = Networked(Id);
        _relay.Kill(stored);
        Assert.Equal(default, _manager.GetNetworkId(stored));

        var next = _relay.Recycle(stored);

        Assert.Equal(stored.Id, next.Id);
        Assert.Equal(default, _manager.GetNetworkId(stored));
        Assert.Equal(Id, _manager.GetNetworkId(next));
    }

    [Fact]
    public void A_network_id_nothing_has_finds_none()
    {
        Networked(Id);

        Assert.False(_manager.TryGetEntity(new NetworkId(new PlayerId(7), 4), out var found));
        Assert.Equal(default, found);
    }
}
