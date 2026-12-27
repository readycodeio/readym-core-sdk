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

    public static void ReadNetwork(this ref Vector2 vector, NetDataReader reader, in NetworkSerializationContext context)
    {
        vector.X = reader.GetFloat();
        vector.Y = reader.GetFloat();
    }
    
    public static void WriteNetwork(this Vector3 vector, NetDataWriter writer, in NetworkSerializationContext context)
    {
        writer.Put(vector.X);
        writer.Put(vector.Y);
        writer.Put(vector.Z);
    }

    public static void ReadNetwork(this ref Vector3 vector, NetDataReader reader, in NetworkSerializationContext context)
    {
        vector.X = reader.GetFloat();
        vector.Y = reader.GetFloat();
        vector.Z = reader.GetFloat();
    }
    
    public static void WriteNetwork(this Vector4 vector, NetDataWriter writer, in NetworkSerializationContext context)
    {
        writer.Put(vector.X);
        writer.Put(vector.Y);
        writer.Put(vector.Z);
        writer.Put(vector.W);
    }

    public static void ReadNetwork(this ref Vector4 vector, NetDataReader reader, in NetworkSerializationContext context)
    {
        vector.X = reader.GetFloat();
        vector.Y = reader.GetFloat();
        vector.Z = reader.GetFloat();
        vector.W = reader.GetFloat();
    }
}
