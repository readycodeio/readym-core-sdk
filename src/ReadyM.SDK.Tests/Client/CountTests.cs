using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>A count is believed only as far as the message goes, before anything is allocated for it.</summary>
public class CountTests
{
    private static readonly NetworkSerializationContext Context = new(
        new StubInternedStrings(), new FakeNetworkedEntities(), new FailOnErrorLogger(), nameof(CountTests));

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(3, 3, true)]
    [InlineData(2, 3, true)]
    [InlineData(4, 3, false)]
    [InlineData(1, 0, false)]
    [InlineData(-1, 3, false)]
    [InlineData(int.MinValue, 3, false)]
    [InlineData(int.MaxValue, 3, false)]
    public void It_is_at_most_the_bytes_left(int sent, int bytesLeft, bool read)
    {
        var writer = new NetDataWriter();
        writer.Put(sent);
        writer.Put(new byte[bytesLeft]);

        Assert.Equal(read, new NetDataReader(writer.CopyData()).TryGetCount(out var count));
        Assert.Equal(read ? sent : 0, count);
    }

    [Theory]
    [InlineData(0u, 0, true)]
    [InlineData(3u, 3, true)]
    [InlineData(2u, 3, true)]
    [InlineData(4u, 3, false)]
    [InlineData(1u, 0, false)]
    [InlineData(int.MaxValue + 1u, 3, false)]
    [InlineData(uint.MaxValue, 3, false)]
    public void One_sent_as_a_uint_is_too(uint sent, int bytesLeft, bool read)
    {
        var writer = new NetDataWriter();
        writer.Put(sent);
        writer.Put(new byte[bytesLeft]);

        Assert.Equal(read, new NetDataReader(writer.CopyData()).TryGetUIntCount(out var count));
        Assert.Equal(read ? (int)sent : 0, count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_count_cut_short_is_refused(int length)
    {
        Assert.False(new NetDataReader(new byte[length]).TryGetCount(out _));
        Assert.False(new NetDataReader(new byte[length]).TryGetUIntCount(out _));
    }

    public static TheoryData<int, bool> Impossible => new()
    {
        { -1, false }, { int.MinValue, false }, { 1_000, false }, { int.MaxValue, false },
        { -1, true }, { int.MinValue, true }, { 1_000, true }, { int.MaxValue, true },
    };

    [Theory]
    [MemberData(nameof(Impossible))]
    public void A_component_with_an_impossible_count_stays_as_it_was(int count, bool dictionary)
    {
        var component = Holding(7);
        var before = Snapshot(component);

        // The list is one item long, and the dictionary after it one key and value
        var message = Snapshot(Holding(8));
        BitConverter.GetBytes(count).CopyTo(message, dictionary ? 8 : 0);
        byte[] delta = [0b11, .. message];

        Assert.False(component.TryReadNetwork(new NetDataReader(message), in Context));
        Assert.False(component.TryReadNetworkTracking(new NetDataReader(message), in Context, 1));
        Assert.False(component.TryReadDelta(new NetDataReader(delta), in Context));
        Assert.False(component.TryReadDeltaTracking(new NetDataReader(delta), in Context, 1));
        Assert.Equal(before, Snapshot(component));
        component.Dispose();
    }

    private static CollectionsComponent Holding(int number)
    {
        var component = new CollectionsComponent();
        var hits = new NativeList<int>(1, AllocatorKind.Default);
        hits.Add(number);
        component.SetHits(hits);
        hits.Dispose();
        var scores = new NativeDictionary<int, float, IntHash>(1, AllocatorKind.Default);
        scores.Add(number, number);
        component.SetScores(scores);
        scores.Dispose();
        return component;
    }

    private static byte[] Snapshot<T>(in T component) where T : struct, INetworkedComponent
    {
        var writer = new NetDataWriter();
        component.WriteNetwork(writer, in Context);
        return writer.CopyData();
    }
}
