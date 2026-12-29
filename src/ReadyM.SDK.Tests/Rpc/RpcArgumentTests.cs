using System.Numerics;
using System.Reflection;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// Every kind of RPC argument, sent by the generated half of one side and handled by the generated half of the other, over one
/// world. Each test runs in both directions.
/// </summary>
public sealed class RpcArgumentTests : IDisposable
{
    private readonly World _world = new();

    public void Dispose() => _world.Dispose();

    // Nothing here is any of these
    private static readonly PlayerId UnknownPlayer = new(4000);
    private static readonly AreaId UnknownArea = new("nobody is here");
    private static readonly CellId UnknownCell = new("nor here");
    private static readonly DimensionId UnknownDimension = new(77);
    private static readonly NetworkId UnknownEntity = new(new PlayerId(7), 999_999);

    private static readonly Address Nowhere = new()
    {
        Player = UnknownPlayer,
        Area = UnknownArea,
        Cell = UnknownCell,
        Dimension = UnknownDimension,
        FullArea = new FullAreaId(UnknownDimension, UnknownArea),
        FullCell = new FullCellId(UnknownDimension, UnknownArea, UnknownCell),
    };

    private static Parcel ParcelOf(int weight, RawEntity owner = default) => new()
    {
        Weight = weight,
        Label = $"parcel {weight}",
        Urgency = Urgency.High,
        Size = new Vector3(1, 2, weight),
        Stamp = new NativeString64("stamp", true),
        Owner = owner,
        To = Nowhere,
    };

    // -- what arrives --------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_primitive_arrives_as_sent(bool toServer)
    {
        _world.SendPrimitives(toServer);

        AssertCall(toServer, true, (byte)200, (sbyte)-100, (short)-30000, (ushort)60000, -2_000_000_000, 4_000_000_000u,
            long.MinValue, ulong.MaxValue, 1.5f, -2.25, '\u017c', "za\u017c\u00f3\u0142\u0107 \U0001F600");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_null_string_arrives_empty(bool toServer)
    {
        if (toServer)
            _world.Client.SendPrimitives(false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 'a', null!);
        else
            _world.Server.SendPrimitives(World.Me, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 'a', null!);

        _world.Carry(toServer);
        Assert.Equal(string.Empty, Assert.Single(_world.Received(toServer).Calls)[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_value_arrives_as_sent(bool toServer)
    {
        var owner = _world.Spawn<Courier>();
        var parcel = ParcelOf(5, EntityHandle.Of(owner).RawEntity);
        _world.SendValues(toServer, parcel);

        AssertCall(toServer, new Vector2(1, 2), new Vector3(1, 2, 3), new Vector4(1, 2, 3, 4), "name", "title", Urgency.High, parcel, 42);
        Assert.Empty(_world.Log.Entries);
    }

    /// <summary>The value is kept with everything beside the entity, which is logged as it is for a component.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_missing_entity_in_a_value_is_none_and_the_handler_runs(bool toServer)
    {
        var owner = _world.Spawn<Courier>();
        var parcel = ParcelOf(5, EntityHandle.Of(owner).RawEntity);
        _world.SendValues(toServer, parcel, carry: false);
        _world.Entities.Delete(owner);
        _world.Carry(toServer);

        parcel.Owner = default;
        Assert.Equal(parcel, Assert.Single(_world.Received(toServer).Calls)[6]);
        Assert.Equal(LogLevel.Error, Assert.Single(_world.Log.Entries).Level);
    }

    /// <summary>An id is only its bytes: that nothing here has it is no reason to change it, or to say anything.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ids_of_nothing_here_arrive_as_sent(bool toServer)
    {
        if (toServer)
            _world.Client.SendIds(UnknownPlayer, UnknownArea, UnknownCell, UnknownDimension, Nowhere.FullArea, Nowhere.FullCell, 42);
        else
            _world.Server.SendIds(World.Me, UnknownPlayer, UnknownArea, UnknownCell, UnknownDimension, Nowhere.FullArea, Nowhere.FullCell, 42);

        _world.Carry(toServer);
        AssertCall(toServer, UnknownPlayer, UnknownArea, UnknownCell, UnknownDimension, Nowhere.FullArea, Nowhere.FullCell, 42);
        Assert.Empty(_world.Log.Entries);
    }

    // -- collections ---------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Collections_arrive_as_sent(bool toServer)
    {
        _world.SendLists(toServer, [1, 2, 3], ["a", "b"], [ParcelOf(1), ParcelOf(2)]);
        _world.SendMaps(toServer, new() { [7] = 1.5f, [8] = 2.5f }, new Dictionary<string, Vector3> { ["here"] = Vector3.One, ["there"] = Vector3.UnitX });

        AssertLists(toServer, 0, [1, 2, 3], ["a", "b"], [ParcelOf(1), ParcelOf(2)]);
        AssertMaps(toServer, 1, new() { [7] = 1.5f, [8] = 2.5f }, new() { ["here"] = Vector3.One, ["there"] = Vector3.UnitX });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Empty_and_null_collections_arrive_empty(bool toServer)
    {
        _world.SendLists(toServer, [], [], []);
        _world.SendLists(toServer, null, null, null);
        _world.SendMaps(toServer, [], new Dictionary<string, Vector3>());
        _world.SendMaps(toServer, null, null);

        AssertLists(toServer, 0, [], [], []);
        AssertLists(toServer, 1, [], [], []);
        AssertMaps(toServer, 2, [], []);
        AssertMaps(toServer, 3, [], []);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_dictionary_that_is_no_Dictionary_is_sent_too(bool toServer)
    {
        IReadOnlyDictionary<string, Vector3> places = new SortedDictionary<string, Vector3> { ["b"] = Vector3.One, ["a"] = Vector3.UnitY };
        _world.SendMaps(toServer, [], places);

        AssertMaps(toServer, 0, [], new() { ["a"] = Vector3.UnitY, ["b"] = Vector3.One });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_next_message_fills_the_same_collections_and_keeps_nothing_of_the_one_before(bool toServer)
    {
        _world.SendLists(toServer, [1, 2, 3], ["a", "b", "c"], [ParcelOf(1), ParcelOf(2)]);
        _world.SendLists(toServer, [9], ["z"], []);
        _world.SendMaps(toServer, new() { [1] = 1, [2] = 2 }, new Dictionary<string, Vector3> { ["old"] = Vector3.One });
        _world.SendMaps(toServer, new() { [3] = 3 }, new Dictionary<string, Vector3> { ["new"] = Vector3.Zero });

        AssertLists(toServer, 1, [9], ["z"], []);
        AssertMaps(toServer, 3, new() { [3] = 3 }, new() { ["new"] = Vector3.Zero });
        var kept = _world.Received(toServer).Collections;
        Assert.Same(kept[0], kept[2]);
        Assert.Same(kept[1], kept[3]);
        Assert.Same(kept[4], kept[5]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Native_memory_is_disposed_with_the_handler_class(bool toServer)
    {
        _world.SendLists(toServer, [1], [], []);
        _world.SendMaps(toServer, new() { [1] = 1 }, new Dictionary<string, Vector3>());
        object handlers = toServer ? _world.Server : _world.Client;
        Assert.True(Field<NativeList<int>>(handlers, "__Lists_numbers").IsCreated);
        Assert.True(Field<NativeDictionary<int, float, IntHash>>(handlers, "__Maps_scores").IsCreated);

        ((IDisposable)handlers).Dispose();

        Assert.False(Field<NativeList<int>>(handlers, "__Lists_numbers").IsCreated);
        Assert.False(Field<NativeDictionary<int, float, IntHash>>(handlers, "__Maps_scores").IsCreated);
    }

    // -- entities --------------------------------------------------------------------------------------

    public enum Mode { Unmarked, Default, Skip, Report }

    public static IEnumerable<object[]> Everywhere
        => new[] { true, false }.SelectMany(toServer => Enum.GetValues<Mode>().Select(mode => new object[] { toServer, mode }));

    [Theory]
    [MemberData(nameof(Everywhere))]
    public void Entities_that_are_here_arrive_and_null_arrives_as_null(bool toServer, Mode mode)
    {
        var (first, second) = (_world.Spawn<Courier>(), _world.Spawn<Courier>());

        _world.SendCouriers(toServer, mode, first, second);
        _world.SendCouriers(toServer, mode, first, null);

        Assert.Equal([[Id(first), Id(second), 42], [Id(first), null, 42]], _world.Received(toServer).Calls);
        Assert.Empty(_world.Log.Entries);
    }

    [Theory]
    [MemberData(nameof(Everywhere))]
    public void A_required_entity_that_is_not_here(bool toServer, Mode mode)
    {
        var second = _world.Spawn<Courier>();

        _world.DeliverCouriers(toServer, mode, UnknownEntity, _world.NetIdOf(second));

        AssertInvalid(toServer, mode, [null, Id(second), 42], LogLevel.Warning, "courier", $"entity {UnknownEntity}");
    }

    [Theory]
    [MemberData(nameof(Everywhere))]
    public void An_optional_entity_that_is_not_here(bool toServer, Mode mode)
    {
        var first = _world.Spawn<Courier>();

        _world.DeliverCouriers(toServer, mode, _world.NetIdOf(first), UnknownEntity);

        AssertInvalid(toServer, mode, [Id(first), null, 42], LogLevel.Error, "other", $"entity {UnknownEntity}");
    }

    [Theory]
    [MemberData(nameof(Everywhere))]
    public void A_required_entity_of_another_shape(bool toServer, Mode mode)
    {
        var beacon = _world.NetIdOf(_world.Spawn<Beacon>());

        _world.DeliverCouriers(toServer, mode, beacon, default);

        AssertInvalid(toServer, mode, [null, null, 42], LogLevel.Warning, "courier", $"entity {beacon}");
    }

    [Theory]
    [MemberData(nameof(Everywhere))]
    public void An_optional_entity_of_another_shape(bool toServer, Mode mode)
    {
        var first = _world.Spawn<Courier>();
        var beacon = _world.NetIdOf(_world.Spawn<Beacon>());

        _world.DeliverCouriers(toServer, mode, _world.NetIdOf(first), beacon);

        AssertInvalid(toServer, mode, [Id(first), null, 42], LogLevel.Error, "other", $"entity {beacon}");
    }

    [Theory]
    [MemberData(nameof(Everywhere))]
    public void A_required_entity_sent_as_none(bool toServer, Mode mode)
    {
        _world.DeliverCouriers(toServer, mode, default, default);

        AssertInvalid(toServer, mode, [null, null, 42], LogLevel.Warning, "courier", "no entity");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_entity_that_is_gone_cannot_be_sent(bool toServer)
    {
        var (gone, here) = (_world.Spawn<Courier>(), _world.Spawn<Courier>());
        _world.Entities.Delete(gone);

        Assert.Contains("'courier'", Assert.Throws<InvalidOperationException>(() => _world.SendCouriers(toServer, Mode.Unmarked, gone, null)).Message);
        Assert.Contains("'courier'", Assert.Throws<InvalidOperationException>(() => _world.SendCouriers(toServer, Mode.Unmarked, default, null)).Message);
        Assert.Contains("'other'", Assert.Throws<InvalidOperationException>(() => _world.SendCouriers(toServer, Mode.Unmarked, here, gone)).Message);
    }

    private void AssertInvalid(bool toServer, Mode mode, object?[] passed, LogLevel level, string parameter, string entity)
    {
        if (mode is Mode.Unmarked or Mode.Default)
        {
            Assert.Equal(passed, Assert.Single(_world.Received(toServer).Calls));
            Assert.Empty(_world.Log.Entries);
            return;
        }

        Assert.Empty(_world.Received(toServer).Calls);
        if (mode == Mode.Skip)
        {
            Assert.Empty(_world.Log.Entries);
            return;
        }

        var entry = Assert.Single(_world.Log.Entries);
        Assert.Equal(level, entry.Level);
        Assert.Contains($"{(toServer ? nameof(ServerArguments) : nameof(ClientArguments))}.OnReportedCouriers", entry.Message);
        Assert.Contains($"its {parameter} names {entity}, which", entry.Message);
        Assert.Contains(nameof(Courier), entry.Message);
    }

    // -- broken messages ---------------------------------------------------------------------------

    public static IEnumerable<object[]> EveryRpc
        => new[] { true, false }.SelectMany(toServer => new[]
        {
            "Primitives", "Values", "Ids", "Lists", "Maps", "Couriers", "DefaultCouriers", "SkippedCouriers", "ReportedCouriers",
        }.Select(rpc => new object[] { toServer, rpc }));

    /// <summary>Whatever the modes of its entities say, and with the message given back each time.</summary>
    [Theory]
    [MemberData(nameof(EveryRpc))]
    public void A_message_cut_anywhere_never_reaches_a_handler(bool toServer, string rpc)
    {
        var (first, second) = (_world.Spawn<Courier>(), _world.Spawn<Courier>());
        switch (rpc)
        {
            case "Primitives": _world.SendPrimitives(toServer, carry: false); break;
            case "Values": _world.SendValues(toServer, ParcelOf(5), carry: false); break;
            case "Ids": _world.SendIds(toServer, Nowhere, carry: false); break;
            case "Lists": _world.SendLists(toServer, [1, 2], ["a", "bc"], [ParcelOf(1)], carry: false); break;
            case "Maps": _world.SendMaps(toServer, new() { [1] = 2 }, new Dictionary<string, Vector3> { ["here"] = Vector3.One }, carry: false); break;
            case "Couriers": _world.SendCouriers(toServer, Mode.Unmarked, first, second, carry: false); break;
            case "DefaultCouriers": _world.SendCouriers(toServer, Mode.Default, first, second, carry: false); break;
            case "SkippedCouriers": _world.SendCouriers(toServer, Mode.Skip, first, second, carry: false); break;
            case "ReportedCouriers": _world.SendCouriers(toServer, Mode.Report, first, second, carry: false); break;
        }

        var (code, message) = _world.Sent(toServer);
        for (var length = 0; length < message.Length; length++)
        {
            _world.Log.Entries.Clear();
            _world.Deliver(toServer, code, message[..length]);

            // What follows the cut in the value is still read, and may look like an entity that is not here
            var entry = _world.Log.Entries[^1];
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.Contains($"Dropped {rpc} from ", entry.Message);
            Assert.Contains($"{(toServer ? nameof(ServerArguments) : nameof(ClientArguments))}.On{rpc}", entry.Message);
        }

        Assert.Empty(_world.Received(toServer).Calls);

        // What a broken message left in a collection is not in the next one
        _world.Deliver(toServer, code, message);
        Assert.Single(_world.Received(toServer).Calls);
        if (rpc == "Lists")
            AssertLists(toServer, 0, [1, 2], ["a", "bc"], [ParcelOf(1)]);
        if (rpc == "Maps")
            AssertMaps(toServer, 0, new() { [1] = 2 }, new() { ["here"] = Vector3.One });
    }

    public static TheoryData<bool, int> ImpossibleCounts => new()
    {
        { true, -1 }, { true, int.MinValue }, { true, 1_000 }, { true, int.MaxValue },
        { false, -1 }, { false, int.MinValue }, { false, 1_000 }, { false, int.MaxValue },
    };

    /// <summary>Each collection in turn has a count no message can hold. Nothing grows for it.</summary>
    [Theory]
    [MemberData(nameof(ImpossibleCounts))]
    public void A_collection_with_an_impossible_count_never_reaches_a_handler(bool toServer, int count)
    {
        // A list of one item and an empty one, so the counts are 8, 4 and 4 bytes from each other
        _world.SendLists(toServer, [1], [], [], carry: false);
        var lists = _world.Sent(toServer);
        _world.SendMaps(toServer, [], new Dictionary<string, Vector3>(), carry: false);
        var maps = _world.Sent(toServer);

        foreach (var (sent, offset) in new[] { (lists, 0), (lists, 8), (lists, 12), (maps, 0), (maps, 4) })
        {
            var message = sent.Arguments.ToArray();
            BitConverter.GetBytes(count).CopyTo(message, offset);
            _world.Log.Entries.Clear();

            _world.Deliver(toServer, sent.Code, message);

            Assert.Contains("the message is cut short or broken", Assert.Single(_world.Log.Entries).Message);
        }

        Assert.Empty(_world.Received(toServer).Calls);
        object handlers = toServer ? _world.Server : _world.Client;
        Assert.InRange(Field<NativeList<int>>(handlers, "__Lists_numbers").Capacity, 0, 8);
        Assert.Equal(0, Field<List<string>>(handlers, "__Lists_words").Capacity);
        Assert.Equal(0, Field<List<Parcel>>(handlers, "__Lists_parcels").Capacity);
        Assert.Equal(0, Field<Dictionary<string, Vector3>>(handlers, "__Maps_places").Capacity);
    }

    // ---------------------------------------------------------------------------------------------

    private static int Id(in Courier courier) => EntityHandle.Of(courier).Id;

    private static T Field<T>(object instance, string name)
        => (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private void AssertCall(bool toServer, params object?[] arguments)
        => Assert.Equal(arguments, Assert.Single(_world.Received(toServer).Calls));

    private void AssertLists(bool toServer, int call, List<int> numbers, List<string> words, List<Parcel> parcels)
    {
        var arguments = _world.Received(toServer).Calls[call];
        Assert.Equal(numbers, arguments[0]);
        Assert.Equal(words, arguments[1]);
        Assert.Equal(parcels, arguments[2]);
        Assert.Equal(42, arguments[3]);
    }

    private void AssertMaps(bool toServer, int call, Dictionary<int, float> scores, Dictionary<string, Vector3> places)
    {
        var arguments = _world.Received(toServer).Calls[call];
        Assert.Equal(scores, arguments[0]);
        Assert.Equal(places, arguments[1]);
        Assert.Equal(42, arguments[2]);
    }

    /// <summary>
    /// A client's and a server's handlers over one world, and the wire between them. The server's look entities up in the same
    /// world, which its own entity api would do across the interop boundary.
    /// </summary>
    private sealed class World : IDisposable
    {
        public static readonly PlayerId Me = new(1);

        private readonly TestContainer _container = new();
        private readonly ArchetypeRegistry _archetypes;
        private readonly FakeRpcClient _toServer = new();
        private readonly FakeRpcRelay _toClient = new();
        private readonly RpcApi _rpc;
        private readonly SystemRoot _frames;

        public World()
        {
            var store = new EntityStore();
            _archetypes = new ArchetypeRegistry(store, new FailOnErrorLogger(), ScannedArchetypes.All(), []);
            _archetypes.SetThread(Thread.CurrentThread);

            _container.Init();
            _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
            _container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
            _container.RegisterSingleton(store);
            _container.RegisterSingleton(_archetypes);
            _container.RegisterSingleton<IArchetypeNames>(_archetypes);
            _container.RegisterSingleton<IPlayerIdProvider>(new LocalPlayer());
            _container.RegisterSingleton<INetworkedEntityManager, NetworkedEntityManager>();
            GeneratedShapes.RegisterEntityHandlersFixMe(_container, typeof(RpcArgumentTests).Assembly);
            GeneratedShapes.RegisterServicesFixMe(_container, typeof(RpcArgumentTests).Assembly);
            _container.RegisterSingleton<EntityHandlerRegistry>();
            _container.RegisterSingleton<ClientEntityLifecycle>();
            _container.RegisterSingleton<ShapeMappingRegistry>();
            _container.RegisterSingleton<ClientEntityApi>();
            _container.RegisterMapping<IEntityApi, ClientEntityApi>();
            _container.RegisterSingleton<IEntities, ClientEntities>();
            _container.StartEntityLifecycle();
            Entities = _container.Resolve<IEntities>();

            var networked = _container.Resolve<INetworkedEntityManager>();
            var api = _container.Resolve<IEntityApi>();
            var receive = new ReceiveSystem(Log);
            _frames = new SystemRoot(store);
            _frames.Add(receive);
            Client.LateBind(_toServer, new StubInternedStrings(), networked, api, Log, receive.Scheduler);
            Client.OnScopeStart();

            _rpc = _toClient.CreateRpcApi(Log);
            Server.LateBind(_rpc, new StubInternedStrings(), networked, api, Log);
            Server.OnScopeStart();
        }

        public void Dispose()
        {
            _rpc.Dispose();
            _container.Dispose();
            _archetypes.Dispose();
        }

        public LevelLogger Log { get; } = new();

        public IEntities Entities { get; }

        public ClientArguments Client { get; } = new();

        public ServerArguments Server { get; } = new();

        public ReceivedArguments Received(bool toServer) => toServer ? Server.Received : Client.Received;

        public T Spawn<T>() where T : struct, IArchetype => Entities.Create<T>();

        public NetworkId NetIdOf<T>(in T shape) where T : struct, IArchetypeQueryable
            => EntityHandle.Of(shape).GetComponent<MetadataComponent>().NetId;

        /// <summary>The code and the arguments of the last message sent.</summary>
        public (RelayMessageCode Code, byte[] Arguments) Sent(bool toServer)
        {
            var reader = new NetDataReader(toServer ? _toServer.Messages[^1].Writer.CopyData() : _toClient.Sent[^1].Message);
            return ((RelayMessageCode)reader.GetVarUShort(), reader.GetRemainingBytes());
        }

        public void Carry(bool toServer)
        {
            var (code, arguments) = Sent(toServer);
            Deliver(toServer, code, arguments);
        }

        public void Deliver(bool toServer, RelayMessageCode code, byte[] arguments)
        {
            if (toServer)
            {
                var body = new NetDataWriter();
                body.Put(arguments);
                _toClient.Deliver(code, Me, body, DimensionId.Main);
                return;
            }

            var message = ReceivedMessage.Of(arguments);
            _toServer.Deliver(code, message);
            _frames.Update(default);
            Assert.True(message.IsNull, "the message was not given back");
        }

        public void SendPrimitives(bool toServer, bool carry = true)
        {
            if (toServer)
                Client.SendPrimitives(true, 200, -100, -30000, 60000, -2_000_000_000, 4_000_000_000, long.MinValue, ulong.MaxValue, 1.5f, -2.25, '\u017c', "za\u017c\u00f3\u0142\u0107 \U0001F600");
            else
                Server.SendPrimitives(Me, true, 200, -100, -30000, 60000, -2_000_000_000, 4_000_000_000, long.MinValue, ulong.MaxValue, 1.5f, -2.25, '\u017c', "za\u017c\u00f3\u0142\u0107 \U0001F600");

            if (carry)
                Carry(toServer);
        }

        public void SendValues(bool toServer, Parcel parcel, bool carry = true)
        {
            var (name, title) = (new NativeString64("name", true), new NativeString256("title", false));
            if (toServer)
                Client.SendValues(new(1, 2), new(1, 2, 3), new(1, 2, 3, 4), name, title, Urgency.High, parcel, 42);
            else
                Server.SendValues(Me, new(1, 2), new(1, 2, 3), new(1, 2, 3, 4), name, title, Urgency.High, parcel, 42);

            if (carry)
                Carry(toServer);
        }

        public void SendIds(bool toServer, Address ids, bool carry = true)
        {
            if (toServer)
                Client.SendIds(ids.Player, ids.Area, ids.Cell, ids.Dimension, ids.FullArea, ids.FullCell, 42);
            else
                Server.SendIds(Me, ids.Player, ids.Area, ids.Cell, ids.Dimension, ids.FullArea, ids.FullCell, 42);

            if (carry)
                Carry(toServer);
        }

        /// <summary>Null numbers are sent as a list that was never created.</summary>
        public void SendLists(bool toServer, List<int>? numbers, IReadOnlyList<string>? words, IReadOnlyList<Parcel>? parcels, bool carry = true)
        {
            var native = default(NativeList<int>);
            if (numbers is not null)
            {
                native.TryCreate(AllocatorKind.Default);
                foreach (var number in numbers)
                    native.Add(number);
            }

            var sent = numbers is null ? default : native.AsReadOnly();
            if (toServer)
                Client.SendLists(sent, words!, parcels!, 42);
            else
                Server.SendLists(Me, sent, words!, parcels!, 42);

            if (numbers is not null)
                native.Dispose();
            if (carry)
                Carry(toServer);
        }

        /// <summary>Null scores are sent as a dictionary that was never created.</summary>
        public void SendMaps(bool toServer, Dictionary<int, float>? scores, IReadOnlyDictionary<string, Vector3>? places, bool carry = true)
        {
            var native = default(NativeDictionary<int, float, IntHash>);
            if (scores is not null)
            {
                native.TryCreate(AllocatorKind.Default);
                foreach (var score in scores)
                    native.Add(score.Key, score.Value);
            }

            var sent = scores is null ? default : native.AsReadOnly();
            if (toServer)
                Client.SendMaps(sent, places!, 42);
            else
                Server.SendMaps(Me, sent, places!, 42);

            if (scores is not null)
                native.Dispose();
            if (carry)
                Carry(toServer);
        }

        public void SendCouriers(bool toServer, Mode mode, Courier courier, Courier? other, bool carry = true)
        {
            switch (mode, toServer)
            {
                case (Mode.Unmarked, true): Client.SendCouriers(courier, other, 42); break;
                case (Mode.Unmarked, false): Server.SendCouriers(Me, courier, other, 42); break;
                case (Mode.Default, true): Client.SendDefaultCouriers(courier, other, 42); break;
                case (Mode.Default, false): Server.SendDefaultCouriers(Me, courier, other, 42); break;
                case (Mode.Skip, true): Client.SendSkippedCouriers(courier, other, 42); break;
                case (Mode.Skip, false): Server.SendSkippedCouriers(Me, courier, other, 42); break;
                case (Mode.Report, true): Client.SendReportedCouriers(courier, other, 42); break;
                case (Mode.Report, false): Server.SendReportedCouriers(Me, courier, other, 42); break;
            }

            if (carry)
                Carry(toServer);
        }

        /// <summary>Delivers a message that names these, which no sender here could write.</summary>
        public void DeliverCouriers(bool toServer, Mode mode, NetworkId courier, NetworkId other)
        {
            var code = mode switch
            {
                Mode.Unmarked => ServerRpcManifest.CouriersCode,
                Mode.Default => ServerRpcManifest.DefaultCouriersCode,
                Mode.Skip => ServerRpcManifest.SkippedCouriersCode,
                _ => ServerRpcManifest.ReportedCouriersCode,
            };
            var writer = new NetDataWriter();
            writer.Put(courier);
            writer.Put(other);
            writer.Put(42);
            Deliver(toServer, code + ServerRpcManifest.Offset, writer.CopyData());
        }

        private sealed class LocalPlayer : IPlayerIdProvider
        {
            public PlayerId? PlayerId { get; } = new(7);
        }

        private sealed class TestContainer : DependencyContainerBase;
    }

    private sealed class LevelLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
