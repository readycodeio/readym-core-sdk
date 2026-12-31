using System.Numerics;
using System.Reflection;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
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

    // -- nullables -----------------------------------------------------------------------------------

    /// <summary>A value of every kind there is a nullable of, by its parameter of NullableParameters. An entity's is spawned.</summary>
    private static readonly Dictionary<string, object> Kinds = new()
    {
        ["flag"] = true,
        ["small"] = (byte)200,
        ["signed"] = (sbyte)-100,
        ["number"] = (short)-30000,
        ["count"] = (ushort)60000,
        ["whole"] = -2_000_000_000,
        ["natural"] = 4_000_000_000u,
        ["big"] = long.MinValue,
        ["biggest"] = ulong.MaxValue,
        ["real"] = 1.5f,
        ["precise"] = -2.25,
        ["letter"] = '\u017c',
        ["text"] = "text",
        ["urgency"] = Urgency.High,
        ["two"] = new Vector2(1, 2),
        ["three"] = new Vector3(1, 2, 3),
        ["four"] = new Vector4(1, 2, 3, 4),
        ["name"] = new NativeString64("name", true),
        ["title"] = new NativeString256("title", false),
        ["player"] = UnknownPlayer,
        ["area"] = UnknownArea,
        ["cell"] = UnknownCell,
        ["dimension"] = UnknownDimension,
        ["archetype"] = new ArchetypeId(7),
        ["fullArea"] = Nowhere.FullArea,
        ["fullCell"] = Nowhere.FullCell,
        ["to"] = Nowhere,
    };

    public static IEnumerable<object[]> EveryKind
        => new[] { true, false }.SelectMany(toServer => Kinds.Keys.Append("entity").Select(kind => new object[] { toServer, kind }));

    [Theory]
    [MemberData(nameof(EveryKind))]
    public void A_nullable_of_every_kind_arrives_alone_among_nulls(bool toServer, string kind)
    {
        var values = new Dictionary<string, object> { [kind] = kind == "entity" ? SpawnedEntity() : Kinds[kind] };

        AssertNullables(toServer, values);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nullables_that_are_all_null_arrive_so(bool toServer) => AssertNullables(toServer, []);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nullables_that_are_all_there_arrive_as_sent(bool toServer)
        => AssertNullables(toServer, new(Kinds) { ["entity"] = SpawnedEntity() });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_nullable_that_is_the_default_value_does_not_arrive_as_null(bool toServer)
        => AssertNullables(toServer, Kinds.ToDictionary(
            kind => kind.Key, kind => kind.Value is string ? "" : Activator.CreateInstance(kind.Value.GetType())!));

    /// <summary>Of what it holds, only a null string arrives as another, an empty one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nullable_items_arrive_as_sent(bool toServer)
    {
        SendNullableItems(toServer);
        _world.Carry(toServer);

        AssertNullableItems(toServer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_nullable_collection_that_is_null_arrives_empty(bool toServer)
    {
        if (toServer)
            _world.Client.SendNullableItems([null], null, null, null, null, 42);
        else
            _world.Server.SendNullableItems(World.Me, [null], null, null, null, null, 42);
        _world.Carry(toServer);

        AssertCall(toServer, new List<int?> { null }, new List<Parcel?>(), new Dictionary<string, Vector3?>(), new List<string>(),
            new Dictionary<int, string>(), 42);
    }

    private object SpawnedEntity() => EntityHandle.Of(_world.Spawn<Courier>()).RawEntity;

    /// <summary>Sends these with every other one null, as parameters, then as the members of a value and of a nullable one.</summary>
    private void AssertNullables(bool toServer, Dictionary<string, object> values)
    {
        _world.SendNullableParameters(toServer, values);
        _world.SendNullableMembers(toServer, values, there: true);
        _world.SendNullableMembers(toServer, values, there: false);

        var arrived = new Dictionary<string, object>(values);
        arrived.TryAdd("text", string.Empty);
        var members = World.MembersOf(arrived);
        object?[][] calls = [World.ParametersOf(arrived), [members, members, 42], [members, null, 42]];
        Assert.Equal(calls.Select(call => call.Select(Comparable)), _world.Received(toServer).Calls.Select(call => call.Select(Comparable)));
        Assert.Empty(_world.Log.Entries);
    }

    // A boxed RawEntity throws when it is compared
    private static object? Comparable(object? argument) => argument switch
    {
        RawEntity entity => entity.ToString(),
        Nullables members => typeof(Nullables).GetFields().Select(field => Comparable(field.GetValue(members))).ToList(),
        _ => argument,
    };

    private void SendNullableItems(bool toServer)
    {
        var places = new Dictionary<string, Vector3?> { ["here"] = Vector3.One, ["nowhere"] = null };
        var names = new Dictionary<int, string?> { [1] = "one", [2] = null };
        if (toServer)
            _world.Client.SendNullableItems([1, null, 3], [null, ParcelOf(1)], places, ["a", null], names, 42);
        else
            _world.Server.SendNullableItems(World.Me, [1, null, 3], [null, ParcelOf(1)], places, ["a", null], names, 42);
    }

    private void AssertNullableItems(bool toServer)
        => AssertCall(toServer, new List<int?> { 1, null, 3 }, new List<Parcel?> { null, ParcelOf(1) },
            new Dictionary<string, Vector3?> { ["here"] = Vector3.One, ["nowhere"] = null }, new List<string> { "a", "" },
            new Dictionary<int, string> { [1] = "one", [2] = "" }, 42);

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

    /// <summary>
    /// What the message, its reader and the way to the handler allocate is the same without these, given as many bytes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Collections_and_nullables_received_again_allocate_nothing(bool toServer)
    {
        const int count = 50;
        _world.SendNumbers(toServer, count);
        var numbers = _world.Sent(toServer);
        _world.SendPlain(toServer);
        var plain = _world.Sent(toServer);
        var padded = new byte[numbers.Arguments.Length];
        plain.Arguments.CopyTo(padded, 0);

        var withCollections = _world.AllocatedReceiving(toServer, numbers.Code, numbers.Arguments);
        var without = _world.AllocatedReceiving(toServer, plain.Code, padded);

        Assert.Equal(without, withCollections);
        // Last items 49 and 49, the value 1 of key 1 in both dictionaries, 5 and null, items null and 7, and 42 after them; then 42 alone
        Assert.Equal(World.Receptions * (49 + 1 + 49 + 1 + 5 + 1000 + 2000 + 7 + 42 + 42), _world.Received(toServer).Sum);
        Assert.Empty(_world.Log.Entries);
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

    public enum Missing { Default, Deleted, NotNetworked }

    public static IEnumerable<object[]> EverythingMissing
        => Everywhere.SelectMany(at => Enum.GetValues<Missing>().Select(missing => new[] { at[0], at[1], missing }));

    [Theory]
    [MemberData(nameof(EverythingMissing))]
    public void A_required_entity_that_is_not_here_is_sent_as_none(bool toServer, Mode mode, Missing missing)
    {
        var here = _world.Spawn<Courier>();

        _world.SendCouriers(toServer, mode, NotHere(missing), here);

        AssertInvalid(toServer, mode, [null, Id(here), 42], LogLevel.Warning, "courier", "no entity");
    }

    [Theory]
    [MemberData(nameof(EverythingMissing))]
    public void An_optional_entity_that_is_not_here_is_sent_as_null(bool toServer, Mode mode, Missing missing)
    {
        var here = _world.Spawn<Courier>();

        _world.SendCouriers(toServer, mode, here, NotHere(missing));

        Assert.Equal([Id(here), null, 42], Assert.Single(_world.Received(toServer).Calls));
        Assert.Empty(_world.Log.Entries);
    }

    private static T As<T>(EntityHandle handle) where T : struct, IArchetypeQueryable => new() { Handle = handle };

    private Courier NotHere(Missing missing)
    {
        if (missing == Missing.Default)
            return default;

        // A mod cannot hold a local entity as a networked shape, so this forces one
        if (missing == Missing.NotNetworked)
            return As<Courier>(EntityHandle.Of(_world.Entities.Create<Client.Fixtures.Prop>()));

        var courier = _world.Spawn<Courier>();
        _world.Entities.Delete(courier);
        return courier;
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
            "NullableParameters", "NullableMembers", "NullableItems",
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
            case "NullableParameters": _world.SendNullableParameters(toServer, Kinds, carry: false); break;
            case "NullableMembers": _world.SendNullableMembers(toServer, Kinds, there: true, carry: false); break;
            case "NullableItems": SendNullableItems(toServer); break;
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
        if (rpc == "NullableItems")
            AssertNullableItems(toServer);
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

        private readonly SharedWorld _shared = new();
        private readonly FakeRpcClient _toServer = new();
        private readonly FakeRpcRelay _toClient = new();
        private readonly RpcApi _rpc;

        public World()
        {
            Client.LateBind(_toServer, new StubInternedStrings(), _shared.Networked, _shared.Api, Log, _shared.Ecs, TestContracts.OfExternalMod(), ServerRpcManifest.Id);
            Client.OnScopeStart();

            _rpc = _toClient.CreateRpcApi(Log);
            Server.LateBind(_rpc, new StubInternedStrings(), _shared.Networked, _shared.Api, Log, TestContracts.OfExternalMod(), ServerRpcManifest.Id);
            Server.OnScopeStart();
        }

        public void Dispose()
        {
            _rpc.Dispose();
            _shared.Dispose();
        }

        public LevelLogger Log => _shared.Log;

        public IEntities Entities => _shared.Entities;

        public ClientArguments Client { get; } = new();

        public ServerArguments Server { get; } = new();

        public ReceivedArguments Received(bool toServer) => toServer ? Server.Received : Client.Received;

        public T Spawn<T>() where T : struct, IArchetype => Entities.Create<T>();

        public NetworkId NetIdOf<T>(in T shape) where T : struct, IArchetypeQueryable => _shared.NetIdOf(shape);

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
            _shared.Tick();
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

        private const int WarmUp = 10;
        private const int Measured = 100;

        /// <summary>How often <see cref="AllocatedReceiving"/> delivers its message.</summary>
        public const int Receptions = WarmUp + Measured;

        /// <summary>What this thread allocates for receiving the same message again and again, after the first few times.</summary>
        public long AllocatedReceiving(bool toServer, RelayMessageCode code, byte[] arguments)
        {
            var body = new NetDataWriter();
            body.Put(arguments);
            var reader = new NetDataReader(arguments);
            var before = 0L;
            for (var i = 0; i < Receptions; i++)
            {
                if (i == WarmUp)
                    before = GC.GetAllocatedBytesForCurrentThread();

                if (toServer)
                {
                    _toClient.Deliver(code, Me, body, DimensionId.Main);
                }
                else
                {
                    reader.SetPosition(0);
                    _toServer.Deliver(code, reader);
                }
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        public void SendPlain(bool toServer)
        {
            if (toServer)
                Client.SendPlain(42);
            else
                Server.SendPlain(Me, 42);
        }

        /// <summary>What <c>NullableParameters</c> takes for these, with null for every other one.</summary>
        public static object?[] ParametersOf(Dictionary<string, object> values)
            => [.. typeof(ArgumentRpcContracts).GetMethod(nameof(ArgumentRpcContracts.NullableParameters))!.GetParameters()
                .Select(parameter => parameter.Name == "after" ? 42 : values.GetValueOrDefault(parameter.Name!))];

        public static Nullables MembersOf(Dictionary<string, object> values)
        {
            object members = default(Nullables);
            foreach (var (name, value) in values)
                typeof(Nullables).GetField(char.ToUpperInvariant(name[0]) + name[1..])!.SetValue(members, value);

            return (Nullables)members;
        }

        public void SendNullableParameters(bool toServer, Dictionary<string, object> values, bool carry = true)
        {
            object?[] parameters = toServer ? ParametersOf(values) : [Me, .. ParametersOf(values)];
            object sender = toServer ? Client : Server;
            sender.GetType().GetMethod(nameof(Client.SendNullableParameters))!.Invoke(sender, parameters);

            if (carry)
                Carry(toServer);
        }

        public void SendNullableMembers(bool toServer, Dictionary<string, object> values, bool there, bool carry = true)
        {
            var members = MembersOf(values);
            if (toServer)
                Client.SendNullableMembers(members, there ? members : null, 42);
            else
                Server.SendNullableMembers(Me, members, there ? members : null, 42);

            if (carry)
                Carry(toServer);
        }

        /// <summary>Four collections that count up from 0, and nullables that are there and that are not.</summary>
        public void SendNumbers(bool toServer, int count)
        {
            using var nativeList = new NativeList<int>(count, AllocatorKind.Default);
            using var nativeMap = new NativeDictionary<int, float, IntHash>(count, AllocatorKind.Default);
            var list = Enumerable.Range(0, count).ToList();
            var map = list.ToDictionary(number => number);
            foreach (var number in list)
            {
                nativeList.Add(number);
                nativeMap.Add(number, number);
            }

            if (toServer)
                Client.SendNumbers(nativeList.AsReadOnly(), nativeMap.AsReadOnly(), list, map, 5, null, [null, 7], 42);
            else
                Server.SendNumbers(Me, nativeList.AsReadOnly(), nativeMap.AsReadOnly(), list, map, 5, null, [null, 7], 42);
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
            Deliver(toServer, TestContracts.ExternalModRpc(code), writer.CopyData());
        }
    }
}
