using System.Numerics;
using Friflo.Engine.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Native.Container;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>What the handlers of <see cref="ArgumentRpcContracts"/> were called with, collections copied.</summary>
public sealed class ReceivedArguments
{
    public List<object?[]> Calls { get; } = [];

    /// <summary>The managed collections themselves, which a handler must not keep.</summary>
    public List<object> Collections { get; } = [];

    /// <summary>What the handlers that must not allocate were called with, added up.</summary>
    public int Sum { get; set; }

    public void Add(params object?[] arguments) => Calls.Add(arguments);

    public void AddLists(NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, IReadOnlyList<Parcel> parcels, int after)
    {
        Collections.AddRange([words, parcels]);
        var copied = new List<int>();
        for (var i = 0; i < numbers.Count; i++)
            copied.Add(numbers[i]);
        Add(copied, words.ToList(), parcels.ToList(), after);
    }

    public void AddMaps(NativeDictionary<int, float, IntHash>.ReadOnly scores, IReadOnlyDictionary<string, Vector3> places, int after)
    {
        Collections.Add(places);
        var copied = new Dictionary<int, float>();
        foreach (var score in scores)
            copied.Add(score.Key, score.Value);
        Add(copied, places.ToDictionary(), after);
    }

    public void SumNumbers(
        NativeList<int>.ReadOnly nativeList, NativeDictionary<int, float, IntHash>.ReadOnly nativeMap,
        IReadOnlyList<int> list, IReadOnlyDictionary<int, int> map,
        int? present, int? absent, IReadOnlyList<int?> nullableList, int after)
        => Sum += nativeList[nativeList.Count - 1] + (int)nativeMap[1] + list[^1] + map[1]
               + (present ?? 0) + (absent ?? 1000) + (nullableList[0] ?? 2000) + (nullableList[^1] ?? 0) + after;

    public void AddCouriers(Courier courier, Courier? other, int after)
        => Add(courier.IsValid ? EntityHandle.Of(courier).Id : null, other is { } present ? EntityHandle.Of(present).Id : null, after);
}

[RpcHandlersFor(typeof(ArgumentRpcContracts))]
public sealed partial class ClientArguments : RpcBase
{
    public ReceivedArguments Received { get; } = new();

    partial void OnPrimitives(bool flag, byte small, sbyte signed, short number, ushort count, int whole, uint natural, long big,
        ulong biggest, float real, double precise, char letter, string text)
        => Received.Add(flag, small, signed, number, count, whole, natural, big, biggest, real, precise, letter, text);

    partial void OnValues(Vector2 two, Vector3 three, Vector4 four, NativeString64 name, NativeString256 title, Urgency urgency,
        Parcel parcel, int after)
        => Received.Add(two, three, four, name.ToString(), title.ToString(), urgency, parcel, after);

    partial void OnIds(PlayerId player, AreaId area, CellId cell, DimensionId dimension, FullAreaId header, FullCellId reader, int writer)
        => Received.Add(player, area, cell, dimension, header, reader, writer);

    partial void OnLists(NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, IReadOnlyList<Parcel> parcels, int after)
        => Received.AddLists(numbers, words, parcels, after);

    partial void OnMaps(NativeDictionary<int, float, IntHash>.ReadOnly scores, IReadOnlyDictionary<string, Vector3> places, int after)
        => Received.AddMaps(scores, places, after);

    partial void OnNumbers(NativeList<int>.ReadOnly nativeList, NativeDictionary<int, float, IntHash>.ReadOnly nativeMap,
        IReadOnlyList<int> list, IReadOnlyDictionary<int, int> map,
        int? present, int? absent, IReadOnlyList<int?> nullableList, int after)
        => Received.SumNumbers(nativeList, nativeMap, list, map, present, absent, nullableList, after);

    partial void OnPlain(int after) => Received.Sum += after;

    partial void OnNullableParameters(
        bool? flag, byte? small, sbyte? signed, short? number, ushort? count, int? whole, uint? natural, long? big,
        ulong? biggest, float? real, double? precise, char? letter, string? text, Urgency? urgency, Vector2? two, Vector3? three,
        Vector4? four, NativeString64? name, NativeString256? title, PlayerId? player, AreaId? area, CellId? cell,
        DimensionId? dimension, ArchetypeId? archetype, FullAreaId? fullArea, FullCellId? fullCell, RawEntity? entity,
        Address? to, int after)
        => Received.Add(
            flag, small, signed, number, count, whole, natural, big, biggest, real, precise, letter, text, urgency, two, three,
            four, name, title, player, area, cell, dimension, archetype, fullArea, fullCell, entity, to, after);

    partial void OnNullableMembers(Nullables value, Nullables? other, int after) => Received.Add(value, other, after);

    partial void OnNullableItems(IReadOnlyList<int?> numbers, IReadOnlyList<Parcel?>? parcels,
        IReadOnlyDictionary<string, Vector3?>? places, IReadOnlyList<string?>? words, IReadOnlyDictionary<int, string?>? names, int after)
        => Received.Add(numbers.ToList(), parcels!.ToList(), places!.ToDictionary(), words!.ToList(), names!.ToDictionary(), after);

    partial void OnCouriers(Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnDefaultCouriers(Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnSkippedCouriers(Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnReportedCouriers(Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);
}

[RpcHandlersFor(typeof(ArgumentRpcContracts))]
public sealed partial class ServerArguments : ServerRpcHandlersBase
{
    public ReceivedArguments Received { get; } = new();

    partial void OnPrimitives(RpcContext context, bool flag, byte small, sbyte signed, short number, ushort count, int whole,
        uint natural, long big, ulong biggest, float real, double precise, char letter, string text)
        => Received.Add(flag, small, signed, number, count, whole, natural, big, biggest, real, precise, letter, text);

    partial void OnValues(RpcContext context, Vector2 two, Vector3 three, Vector4 four, NativeString64 name, NativeString256 title,
        Urgency urgency, Parcel parcel, int after)
        => Received.Add(two, three, four, name.ToString(), title.ToString(), urgency, parcel, after);

    partial void OnIds(RpcContext context, PlayerId player, AreaId area, CellId cell, DimensionId dimension, FullAreaId header,
        FullCellId reader, int writer)
        => Received.Add(player, area, cell, dimension, header, reader, writer);

    partial void OnLists(RpcContext context, NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, IReadOnlyList<Parcel> parcels,
        int after)
        => Received.AddLists(numbers, words, parcels, after);

    partial void OnMaps(RpcContext context, NativeDictionary<int, float, IntHash>.ReadOnly scores,
        IReadOnlyDictionary<string, Vector3> places, int after)
        => Received.AddMaps(scores, places, after);

    partial void OnNumbers(RpcContext context, NativeList<int>.ReadOnly nativeList, NativeDictionary<int, float, IntHash>.ReadOnly nativeMap,
        IReadOnlyList<int> list, IReadOnlyDictionary<int, int> map,
        int? present, int? absent, IReadOnlyList<int?> nullableList, int after)
        => Received.SumNumbers(nativeList, nativeMap, list, map, present, absent, nullableList, after);

    partial void OnPlain(RpcContext context, int after) => Received.Sum += after;

    partial void OnNullableParameters(RpcContext context,
        bool? flag, byte? small, sbyte? signed, short? number, ushort? count, int? whole, uint? natural, long? big,
        ulong? biggest, float? real, double? precise, char? letter, string? text, Urgency? urgency, Vector2? two, Vector3? three,
        Vector4? four, NativeString64? name, NativeString256? title, PlayerId? player, AreaId? area, CellId? cell,
        DimensionId? dimension, ArchetypeId? archetype, FullAreaId? fullArea, FullCellId? fullCell, RawEntity? entity,
        Address? to, int after)
        => Received.Add(
            flag, small, signed, number, count, whole, natural, big, biggest, real, precise, letter, text, urgency, two, three,
            four, name, title, player, area, cell, dimension, archetype, fullArea, fullCell, entity, to, after);

    partial void OnNullableMembers(RpcContext context, Nullables value, Nullables? other, int after) => Received.Add(value, other, after);

    partial void OnNullableItems(RpcContext context, IReadOnlyList<int?> numbers, IReadOnlyList<Parcel?>? parcels,
        IReadOnlyDictionary<string, Vector3?>? places, IReadOnlyList<string?>? words, IReadOnlyDictionary<int, string?>? names, int after)
        => Received.Add(numbers.ToList(), parcels!.ToList(), places!.ToDictionary(), words!.ToList(), names!.ToDictionary(), after);

    partial void OnCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnDefaultCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnSkippedCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnReportedCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);
}
