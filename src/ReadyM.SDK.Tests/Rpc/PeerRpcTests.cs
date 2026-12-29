using System.Numerics;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>RPCs between clients: what the generated half of one client sends, handled by that of another.</summary>
public sealed class PeerRpcTests : IDisposable
{
    private static readonly PlayerId Sender = new(500);
    private static readonly NetworkId UnknownEntity = new(new PlayerId(7), 999_999);

    private readonly SharedWorld _world = new();
    private readonly FakeRpcClient _fromSender = new() { PlayerId = Sender };
    private readonly FakeRpcClient _toReceiver = new() { PlayerId = new PlayerId(1) };
    private readonly PeerHandlers _sender = new();
    private readonly PeerHandlers _receiver = new();

    public PeerRpcTests()
    {
        _sender.LateBind(_fromSender, new StubInternedStrings(), _world.Networked, _world.Api, _world.Log, _world.Ecs, TestContracts.OfExternalMod(), ServerRpcManifest.Id);
        _receiver.LateBind(_toReceiver, new StubInternedStrings(), _world.Networked, _world.Api, _world.Log, _world.Ecs, TestContracts.OfExternalMod(), ServerRpcManifest.Id);
        _receiver.OnScopeStart();
    }

    public void Dispose()
    {
        _receiver.Dispose();
        _world.Dispose();
    }

    private byte[] Sent() => _fromSender.Messages[^1].Writer.CopyData();

    private void Deliver(byte[] bytes)
    {
        var message = ReceivedMessage.Of(bytes);
        _toReceiver.DeliverRelayed(message);
        _world.Tick();
        Assert.True(message.IsNull, "the message was not given back");
    }

    // Where the arguments start, after what the relay reads
    private static int HeaderLength(byte[] message)
    {
        var reader = new NetDataReader(message);
        reader.GetCustomRelayEventHeader((RelayMessageCode)reader.GetVarUShort());
        return reader.Position;
    }

    private void SendLists(int[] numbers, string[] words)
    {
        using var native = new NativeList<int>(numbers.Length, AllocatorKind.Default);
        foreach (var number in numbers)
            native.Add(number);

        _sender.SendPeerLists(native.AsReadOnly(), words, 42);
    }

    [Fact]
    public void Entities_arrive_with_the_player_who_sent_them()
    {
        var (first, second, third) = (Spawn(), Spawn(), Spawn());

        _sender.SendPeerCouriers(first, second, third, 42);
        Deliver(Sent());
        _sender.SendPeerCouriers(first, second, null, 42);
        Deliver(Sent());

        Assert.Equal([[Sender, Id(first), Id(second), Id(third), 42], [Sender, Id(first), Id(second), null, 42]], _receiver.Received.Calls);
        Assert.Empty(_world.Log.Entries);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void An_entity_that_is_not_here_does_what_the_contract_says(int missing)
    {
        var couriers = new[] { Spawn(), Spawn(), Spawn() };
        _sender.SendPeerCouriers(couriers[0], couriers[1], couriers[2], 42);
        var message = new NetDataWriter();
        message.Put(Sent()[..HeaderLength(Sent())]);
        for (var i = 0; i < couriers.Length; i++)
            message.Put(i == missing ? UnknownEntity : _world.NetIdOf(couriers[i]));
        message.Put(42);

        Deliver(message.CopyData());

        if (missing == 0)
            Assert.Equal([Sender, null, Id(couriers[1]), Id(couriers[2]), 42], Assert.Single(_receiver.Received.Calls));
        else
            Assert.Empty(_receiver.Received.Calls);

        if (missing < 2)
        {
            Assert.Empty(_world.Log.Entries);
            return;
        }

        var entry = Assert.Single(_world.Log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains($"{nameof(PeerHandlers)}.OnPeerCouriers: its reported names entity {UnknownEntity}", entry.Message);
    }

    [Fact]
    public void Collections_arrive_and_the_next_message_holds_nothing_of_the_one_before()
    {
        SendLists([1, 2, 3], ["a", "b"]);
        Deliver(Sent());
        SendLists([9], []);
        Deliver(Sent());

        Assert.Equal([[Sender, "1,2,3", "a,b", 42], [Sender, "9", "", 42]], _receiver.Received.Calls);
        Assert.Empty(_world.Log.Entries);
    }

    private static readonly PlayerId Somebody = new(4000);
    private static readonly Address SomebodysAddress = new() { Player = Somebody };
    private static readonly Nullables SomeMembers = new() { Whole = 1, Three = Vector3.One, Player = Somebody, To = SomebodysAddress, Text = "" };

    private void SendNullables()
        => _sender.SendPeerNullables(7, Somebody, Vector3.One, Urgency.High, SomebodysAddress, SomeMembers, [1, null], "note", 42);

    [Fact]
    public void Nullables_arrive_with_and_without_a_value()
    {
        SendNullables();
        Deliver(Sent());
        _sender.SendPeerNullables(null, null, null, null, null, default, null, null, 42);
        Deliver(Sent());

        Assert.Equal(
            [
                [Sender, 7, Somebody, Vector3.One, Urgency.High, SomebodysAddress, SomeMembers, new List<int?> { 1, null }, "note", 42],
                [Sender, null, null, null, null, null, new Nullables { Text = "" }, new List<int?>(), "", 42],
            ],
            _receiver.Received.Calls);
        Assert.Empty(_world.Log.Entries);
    }

    [Theory]
    [InlineData("PeerLists")]
    [InlineData("PeerCouriers")]
    [InlineData("PeerNullables")]
    public void A_message_cut_anywhere_never_reaches_a_handler(string rpc)
    {
        switch (rpc)
        {
            case "PeerLists": SendLists([1, 2], ["a", "bc"]); break;
            case "PeerCouriers": _sender.SendPeerCouriers(Spawn(), Spawn(), Spawn(), 42); break;
            case "PeerNullables": SendNullables(); break;
        }

        var message = Sent();
        for (var length = HeaderLength(message); length < message.Length; length++)
        {
            _world.Log.Entries.Clear();
            Deliver(message[..length]);

            var entry = Assert.Single(_world.Log.Entries);
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.Contains($"Dropped {rpc} from player {Sender} for {nameof(PeerHandlers)}.", entry.Message);
        }

        Assert.Empty(_receiver.Received.Calls);
        Deliver(message);
        Assert.Single(_receiver.Received.Calls);
    }

    private Courier Spawn() => _world.Entities.Create<Courier>();

    private static int Id(in Courier courier) => EntityHandle.Of(courier).Id;
}

[RpcHandlersFor(typeof(PeerRpcContracts))]
public sealed partial class PeerHandlers : RpcBase
{
    public ReceivedArguments Received { get; } = new();

    partial void OnPeerCouriers(PlayerId sender, Courier passed, Courier skipped, Courier? reported, int after)
        => Received.Add(sender, IdOf(passed), IdOf(skipped), reported is { } present ? IdOf(present) : null, after);

    partial void OnPeerLists(PlayerId sender, NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, int after)
    {
        var copied = new List<int>();
        foreach (var number in numbers)
            copied.Add(number);

        Received.Add(sender, string.Join(",", copied), string.Join(",", words), after);
    }

    partial void OnPeerNullables(PlayerId sender, int? number, PlayerId? player, Vector3? at, Urgency? urgency, Address? to, Nullables value,
        IReadOnlyList<int?>? numbers, string? note, int after)
        => Received.Add(sender, number, player, at, urgency, to, value, numbers!.ToList(), note, after);

    private static int? IdOf(in Courier courier) => courier.IsValid ? EntityHandle.Of(courier).Id : null;
}
