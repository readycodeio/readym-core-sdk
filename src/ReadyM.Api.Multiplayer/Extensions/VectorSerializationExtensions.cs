using System.Numerics;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Api.Multiplayer.Extensions;

/// <exclude />
/// <summary>
/// Used in mod-generated code for serializing fields of custom components.
/// </summary>
public static class VectorSerializationExtensions
{
    public static void WriteNetwork(this Vector2 vector, NetDataWriter writer, in NetworkSerializationContext context)
    {
        writer.Put(vector.X);
        writer.Put(vector.Y);
    }

    public static bool TryReadNetwork(this ref Vector2 vector, NetDataReader reader, in NetworkSerializationContext context)
    {
        var ok = true;
        ok &= reader.TryGetFloat(out var x);
        ok &= reader.TryGetFloat(out var y);
        if (!ok)
            return false;

        vector = new Vector2(x, y);
        return true;
    }
    
    public static void WriteNetwork(this Vector3 vector, NetDataWriter writer, in NetworkSerializationContext context)
    {
        writer.Put(vector.X);
        writer.Put(vector.Y);
        writer.Put(vector.Z);
    }

    public static bool TryReadNetwork(this ref Vector3 vector, NetDataReader reader, in NetworkSerializationContext context)
    {
        var ok = true;
        ok &= reader.TryGetFloat(out var x);
        ok &= reader.TryGetFloat(out var y);
        ok &= reader.TryGetFloat(out var z);
        if (!ok)
            return false;

        vector = new Vector3(x, y, z);
        return true;
    }
    
    public static void WriteNetwork(this Vector4 vector, NetDataWriter writer, in NetworkSerializationContext context)
    {
        writer.Put(vector.X);
        writer.Put(vector.Y);
        writer.Put(vector.Z);
        writer.Put(vector.W);
    }

    public static bool TryReadNetwork(this ref Vector4 vector, NetDataReader reader, in NetworkSerializationContext context)
    {
        var ok = true;
        ok &= reader.TryGetFloat(out var x);
        ok &= reader.TryGetFloat(out var y);
        ok &= reader.TryGetFloat(out var z);
        ok &= reader.TryGetFloat(out var w);
        if (!ok)
            return false;

        vector = new Vector4(x, y, z, w);
        return true;
    }
}
