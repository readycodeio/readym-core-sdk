using System.Numerics;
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

    /// <summary>Whether the handlers copy what they get, which a test that counts allocations turns off.</summary>
    public bool Record { get; set; } = true;

    public void Add(params object?[] arguments) => Calls.Add(arguments);

    public void AddLists(NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, IReadOnlyList<Parcel> parcels, int after)
    {
        if (!Record)
            return;

        Collections.AddRange([words, parcels]);
        var copied = new List<int>();
        for (var i = 0; i < numbers.Count; i++)
            copied.Add(numbers[i]);
        Add(copied, words.ToList(), parcels.ToList(), after);
    }

    public void AddMaps(NativeDictionary<int, float, IntHash>.ReadOnly scores, IReadOnlyDictionary<string, Vector3> places, int after)
    {
        if (!Record)
            return;

        Collections.Add(places);
        var copied = new Dictionary<int, float>();
        foreach (var score in scores)
            copied.Add(score.Key, score.Value);
        Add(copied, places.ToDictionary(), after);
    }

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

    partial void OnCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnDefaultCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnSkippedCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);

    partial void OnReportedCouriers(RpcContext context, Courier courier, Courier? other, int after) => Received.AddCouriers(courier, other, after);
}
