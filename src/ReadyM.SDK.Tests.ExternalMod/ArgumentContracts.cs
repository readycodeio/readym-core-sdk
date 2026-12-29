using System.Numerics;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Generators;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>An entity an RPC names.</summary>
[Archetype(Replication = Replication.None)]
public readonly partial struct Courier
{
    public partial int Load { get; set; }
}

/// <summary>Another kind of entity, which is no <see cref="Courier"/>.</summary>
[Archetype(Replication = Replication.None)]
public readonly partial struct Beacon
{
    public partial int Range { get; set; }
}

public enum Urgency : byte
{
    Low,
    High,
}

/// <summary>A value with a field of every kind, other values among them.</summary>
[DeriveINetworkSerializable]
public partial struct Parcel : INetworkSerializable, IEquatable<Parcel>
{
    public int Weight;
    public string? Label;
    public Urgency Urgency;
    public Vector3 Size;
    public NativeString64 Stamp;
    public RawEntity Owner;
    public Address To;

    public readonly bool Equals(Parcel other)
        => Weight == other.Weight && Label == other.Label && Urgency == other.Urgency && Size == other.Size
           && Stamp == other.Stamp && Owner == other.Owner && To.Equals(other.To);

    public override readonly bool Equals(object? obj) => obj is Parcel other && Equals(other);

    public override readonly int GetHashCode() => Weight;
}

/// <summary>A value with every id a mod can name.</summary>
[DeriveINetworkSerializable]
public partial struct Address : INetworkSerializable, IEquatable<Address>
{
    public PlayerId Player;
    public AreaId Area;
    public CellId Cell;
    public DimensionId Dimension;
    public FullAreaId FullArea;
    public FullCellId FullCell;

    public readonly bool Equals(Address other)
        => Player == other.Player && Area == other.Area && Cell == other.Cell && Dimension == other.Dimension
           && FullArea == other.FullArea && FullCell == other.FullCell;

    public override readonly bool Equals(object? obj) => obj is Address other && Equals(other);

    public override readonly int GetHashCode() => Player.GetHashCode();
}

/// <summary>A value with a nullable member of every kind.</summary>
[DeriveINetworkSerializable]
public partial struct Nullables : INetworkSerializable
{
    public bool? Flag;
    public byte? Small;
    public sbyte? Signed;
    public short? Number;
    public ushort? Count;
    public int? Whole;
    public uint? Natural;
    public long? Big;
    public ulong? Biggest;
    public float? Real;
    public double? Precise;
    public char? Letter;
    public string? Text;
    public Urgency? Urgency;
    public Vector2? Two;
    public Vector3? Three;
    public Vector4? Four;
    public NativeString64? Name;
    public NativeString256? Title;
    public PlayerId? Player;
    public AreaId? Area;
    public CellId? Cell;
    public DimensionId? Dimension;
    public ArchetypeId? Archetype;
    public FullAreaId? FullArea;
    public FullCellId? FullCell;
    public RawEntity? Entity;
    public Address? To;
}

/// <summary>An RPC for every kind of parameter, each with one after it that shows that exactly the first was read.</summary>
[RpcContracts]
public static partial class ArgumentRpcContracts
{
    [ClientToServer, ServerToClient]
    public static partial void Primitives(
        bool flag, byte small, sbyte signed, short number, ushort count, int whole, uint natural, long big, ulong biggest,
        float real, double precise, char letter, string text);

    [ClientToServer, ServerToClient]
    public static partial void Values(
        Vector2 two, Vector3 three, Vector4 four, NativeString64 name, NativeString256 title, Urgency urgency, Parcel parcel, int after);

    /// <summary>Named as what the generated code around a handler could name its own.</summary>
    [ClientToServer, ServerToClient]
    public static partial void Ids(
        PlayerId player, AreaId area, CellId cell, DimensionId dimension, FullAreaId header, FullCellId reader, int writer);

    [ClientToServer, ServerToClient]
    public static partial void Lists(
        NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, IReadOnlyList<Parcel> parcels, int after);

    [ClientToServer, ServerToClient]
    public static partial void Maps(
        NativeDictionary<int, float, IntHash>.ReadOnly scores, IReadOnlyDictionary<string, Vector3> places, int after);

    /// <summary>Every kind of collection, and nullables, of values that are no objects.</summary>
    [ClientToServer, ServerToClient]
    public static partial void Numbers(
        NativeList<int>.ReadOnly nativeList, NativeDictionary<int, float, IntHash>.ReadOnly nativeMap,
        IReadOnlyList<int> list, IReadOnlyDictionary<int, int> map,
        int? present, int? absent, IReadOnlyList<int?> nullableList, int after);

    [ClientToServer, ServerToClient]
    public static partial void NullableParameters(
        bool? flag, byte? small, sbyte? signed, short? number, ushort? count, int? whole, uint? natural, long? big,
        ulong? biggest, float? real, double? precise, char? letter, string? text, Urgency? urgency, Vector2? two, Vector3? three,
        Vector4? four, NativeString64? name, NativeString256? title, PlayerId? player, AreaId? area, CellId? cell,
        DimensionId? dimension, ArchetypeId? archetype, FullAreaId? fullArea, FullCellId? fullCell, RawEntity? entity,
        Address? to, int after);

    [ClientToServer, ServerToClient]
    public static partial void NullableMembers(Nullables value, Nullables? other, int after);

    [ClientToServer, ServerToClient]
    public static partial void NullableItems(
        IReadOnlyList<int?> numbers, IReadOnlyList<Parcel?>? parcels, IReadOnlyDictionary<string, Vector3?>? places,
        IReadOnlyList<string?>? words, IReadOnlyDictionary<int, string?>? names, int after);

    /// <summary>What an RPC costs without collections and nullables.</summary>
    [ClientToServer, ServerToClient]
    public static partial void Plain(int after);

    [ClientToServer, ServerToClient]
    public static partial void Couriers(Courier courier, Courier? other, int after);

    [ClientToServer, ServerToClient]
    public static partial void DefaultCouriers(
        [RpcInvalidArg(RpcArgMode.Default)] Courier courier, [RpcInvalidArg(RpcArgMode.InvalidAsDefault)] Courier? other, int after);

    [ClientToServer, ServerToClient]
    public static partial void SkippedCouriers(
        [RpcInvalidArg(RpcArgMode.Skip)] Courier courier, [RpcInvalidArg(RpcArgMode.Skip)] Courier? other, int after);

    [ClientToServer, ServerToClient]
    public static partial void ReportedCouriers(
        [RpcInvalidArg(RpcArgMode.Report)] Courier courier, [RpcInvalidArg(RpcArgMode.Report, LogLevel.Error)] Courier? other, int after);
}
