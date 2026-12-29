using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Client;

/// <summary>An id is only its bytes: reading one looks nothing up and fails only when they are not there.</summary>
public class IdSerializationTests
{
    private readonly FakeNetworkedEntities _entities = new();
    private readonly NetworkSerializationContext _context;

    public IdSerializationTests()
        => _context = new NetworkSerializationContext(new StubInternedStrings(), _entities, new FailOnErrorLogger(), "ids");

    private delegate void Write<T>(T value, NetDataWriter writer, in NetworkSerializationContext context);

    private delegate bool TryRead<T>(ref T value, NetDataReader reader, in NetworkSerializationContext context);

    private void AssertReadsAsSent<T>(T sent, T other, Write<T> write, TryRead<T> tryRead)
        where T : struct, INetSerializable
    {
        var writer = new NetDataWriter();
        write(sent, writer, in _context);
        var bytes = writer.CopyData();

        // The connection's own way of writing the id, which has to stay the same
        writer.Reset();
        writer.Put(sent);
        Assert.Equal(writer.CopyData(), bytes);

        var read = other;
        var reader = new NetDataReader([.. bytes, 42]);
        Assert.True(tryRead(ref read, reader, in _context));
        Assert.Equal(sent, read);
        Assert.Equal(42, reader.GetByte());

        for (var length = 0; length < bytes.Length; length++)
        {
            read = other;
            Assert.False(tryRead(ref read, new NetDataReader(bytes[..length]), in _context));
            Assert.Equal(other, read);
        }

        Assert.Equal(0, _entities.Lookups);
    }

    [Fact]
    public void A_player() => AssertReadsAsSent(new PlayerId(4000), new PlayerId(1),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void An_area() => AssertReadsAsSent(new AreaId("nobody is here"), new AreaId("other"),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void A_cell() => AssertReadsAsSent(new CellId("nor here"), new CellId("other"),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void A_dimension() => AssertReadsAsSent(new DimensionId(77), new DimensionId(1),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void An_area_of_a_dimension() => AssertReadsAsSent(
        new FullAreaId(new DimensionId(77), new AreaId("nobody is here")), new FullAreaId(new DimensionId(1), new AreaId("other")),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void A_cell_of_a_dimension() => AssertReadsAsSent(
        new FullCellId(new DimensionId(77), new AreaId("nobody is here"), new CellId("nor here")),
        new FullCellId(new DimensionId(1), new AreaId("other"), new CellId("other")),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void An_archetype() => AssertReadsAsSent(new ArchetypeId(200), new ArchetypeId(1),
        IdSerializationExtensions.WriteNetwork, IdSerializationExtensions.TryReadNetwork);

    [Fact]
    public void A_network_id() => AssertReadsAsSent(new NetworkId(new PlayerId(4000), 70000), new NetworkId(new PlayerId(1), 1),
        (NetworkId id, NetDataWriter writer, in NetworkSerializationContext context) => id.WriteNetwork(writer, in context),
        (ref NetworkId id, NetDataReader reader, in NetworkSerializationContext context) => id.TryReadNetwork(reader, in context));

    [Fact]
    public void A_component_id() => AssertReadsAsSent(new NetworkedComponentId(200), new NetworkedComponentId(1),
        (NetworkedComponentId id, NetDataWriter writer, in NetworkSerializationContext context) => id.WriteNetwork(writer, in context),
        (ref NetworkedComponentId id, NetDataReader reader, in NetworkSerializationContext context) => id.TryReadNetwork(reader, in context));

    [Fact]
    public void A_component_mask() => AssertReadsAsSent(
        default(NetworkedComponentMask).With(new NetworkedComponentId(200)), default(NetworkedComponentMask).With(new NetworkedComponentId(1)),
        (NetworkedComponentMask mask, NetDataWriter writer, in NetworkSerializationContext context) => mask.WriteNetwork(writer, in context),
        (ref NetworkedComponentMask mask, NetDataReader reader, in NetworkSerializationContext context) => mask.TryReadNetwork(reader, in context));
}
