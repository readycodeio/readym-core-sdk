using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Client;

/// <summary>A stored entity crosses the network as its network id, and a missing one is an error read as none.</summary>
public class EntityRefSerializationTests
{
    private static readonly NetworkId Id = new(new PlayerId(7), 3);
    private static readonly RawEntity Entity = RawEntities.From(12, 2);

    private readonly FakeNetworkedEntities _entities = new();
    private readonly ErrorRecordingLogger _log = new();
    private readonly NetworkSerializationContext _context;

    public EntityRefSerializationTests()
        => _context = new NetworkSerializationContext(new StubInternedStrings(), _entities, _log, "AimComponent");

    // Followed by a value of its own, which shows that exactly the reference was read
    private NetDataReader Written(RawEntity entity)
    {
        var writer = new NetDataWriter();
        entity.WriteNetwork(writer, in _context);
        writer.Put(42);
        return new NetDataReader(writer.CopyData());
    }

    private static NetDataReader Naming(NetworkId id)
    {
        var writer = new NetDataWriter();
        writer.Put(id);
        writer.Put(42);
        return new NetDataReader(writer.CopyData());
    }

    // Starts as another entity, which a read of none must clear
    private static RawEntity Read(NetDataReader reader, in NetworkSerializationContext context)
    {
        var entity = RawEntities.From(99, 1);
        Assert.True(entity.TryReadNetwork(reader, in context));
        Assert.Equal(42, reader.GetInt());
        return entity;
    }

    [Fact]
    public void An_entity_is_written_as_its_network_id()
    {
        _entities.Add(Id, Entity);

        Assert.Equal(Id, Written(Entity).Get<NetworkId>());
    }

    [Fact]
    public void An_entity_is_read_back()
    {
        _entities.Add(Id, Entity);

        Assert.Equal(Entity, Read(Written(Entity), in _context));
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public void None_is_read_back_as_none_without_a_lookup_or_an_error()
    {
        Assert.Equal(default, Read(Written(default), in _context));
        Assert.Equal(0, _entities.Lookups);
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public void An_entity_with_no_network_id_is_written_as_none()
        => Assert.Equal(default, Written(Entity).Get<NetworkId>());

    [Fact]
    public void An_entity_that_is_not_here_is_one_error_naming_the_component_and_the_id()
    {
        Assert.Equal(default, Read(Naming(Id), in _context));

        var error = Assert.Single(_log.Errors);
        Assert.Contains("AimComponent", error);
        Assert.Contains(Id.ToString(), error);
    }

    [Fact]
    public void Reading_past_an_entity_looks_nothing_up_and_logs_nothing()
    {
        var skipping = _context with { Entities = null };

        Assert.Equal(default, Read(Naming(Id), in skipping));
        Assert.Equal(0, _entities.Lookups);
        Assert.Empty(_log.Errors);
    }
}
