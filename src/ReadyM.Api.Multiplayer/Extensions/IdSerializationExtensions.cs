using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Api.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.Serialization;

namespace ReadyM.Api.Multiplayer.Extensions;

/// <exclude />
/// <summary>
/// Lets generated code write and read an id the way it does every other value. The ids are declared below the context these
/// methods take, so they cannot implement <see cref="INetworkSerializable"/> themselves.
/// </summary>
public static class IdSerializationExtensions
{
    public static void WriteNetwork(this PlayerId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref PlayerId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        if (!reader.TryGetVarUShort(out var id))
            return false;

        value = new PlayerId(id);
        return true;
    }

    public static void WriteNetwork(this AreaId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref AreaId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        var id = default(NativeString256);
        if (!id.TryDeserialize(reader))
            return false;

        value = new AreaId(id);
        return true;
    }

    public static void WriteNetwork(this CellId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref CellId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        var id = default(NativeString256);
        if (!id.TryDeserialize(reader))
            return false;

        value = new CellId(id);
        return true;
    }

    public static void WriteNetwork(this DimensionId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref DimensionId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        if (!reader.TryGetInt(out var id))
            return false;

        value = new DimensionId(id);
        return true;
    }

    public static void WriteNetwork(this FullAreaId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref FullAreaId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        var dimension = default(DimensionId);
        var area = default(AreaId);
        var ok = true;
        ok &= dimension.TryReadNetwork(reader, in context);
        ok &= area.TryReadNetwork(reader, in context);
        if (!ok)
            return false;

        value = new FullAreaId(dimension, area);
        return true;
    }

    public static void WriteNetwork(this FullCellId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref FullCellId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        var dimension = default(DimensionId);
        var area = default(AreaId);
        var cell = default(CellId);
        var ok = true;
        ok &= dimension.TryReadNetwork(reader, in context);
        ok &= area.TryReadNetwork(reader, in context);
        ok &= cell.TryReadNetwork(reader, in context);
        if (!ok)
            return false;

        value = new FullCellId(dimension, area, cell);
        return true;
    }

    public static void WriteNetwork(this ArchetypeId value, NetDataWriter writer, in NetworkSerializationContext context)
        => value.Serialize(writer);

    public static bool TryReadNetwork(this ref ArchetypeId value, NetDataReader reader, in NetworkSerializationContext context)
    {
        if (!reader.TryGetByte(out var id))
            return false;

        value = new ArchetypeId(id);
        return true;
    }
}
