using System;
using LiteNetLib.Utils;
using ReadyM.Native.Container;

namespace ReadyM.Native.Serialization;

/// <summary>How a native string's bytes are written after its length.</summary>
internal enum NativeStringWireForm : byte
{
    Narrow = 0, // 1 byte per character
    Wide = 1, // 2 bytes per character
    WideAsAscii = 2, // 1 byte per character, expanded after deserialization
}

internal enum NativeStringReadError : byte
{
    None,
    TooShort,
    UnknownForm,
    PastCapacity,
}

public static class NetSerializationExtensions
{
    public static unsafe void Serialize(this in NativeString64 str, NetDataWriter writer)
    {
        var bytes = stackalloc byte[NativeString64.Capacity];
        str.CopyTo(bytes);
        Write(writer, bytes, str.Length, str.IsWide);
    }

    public static unsafe void Deserialize(this ref NativeString64 str, NetDataReader reader)
    {
        var bytes = stackalloc byte[NativeString64.Capacity];
        var error = Read(reader, bytes, NativeString64.Capacity, out var length, out var isWide);
        if (error != NativeStringReadError.None)
            throw Broken(error, nameof(NativeString64));

        str = new NativeString64(bytes, length, isWide);
    }

    /// <summary>False where <see cref="Deserialize(ref NativeString64, NetDataReader)"/> throws. The string then stays as it was.</summary>
    public static unsafe bool TryDeserialize(this ref NativeString64 str, NetDataReader reader)
    {
        var bytes = stackalloc byte[NativeString64.Capacity];
        if (Read(reader, bytes, NativeString64.Capacity, out var length, out var isWide) != NativeStringReadError.None)
            return false;

        str = new NativeString64(bytes, length, isWide);
        return true;
    }

    public static unsafe void Serialize(this in NativeString256 str, NetDataWriter writer)
    {
        var bytes = stackalloc byte[NativeString256.Capacity];
        str.CopyTo(bytes);
        Write(writer, bytes, str.Length, str.IsWide);
    }

    public static unsafe void Deserialize(this ref NativeString256 str, NetDataReader reader)
    {
        var bytes = stackalloc byte[NativeString256.Capacity];
        var error = Read(reader, bytes, NativeString256.Capacity, out var length, out var isWide);
        if (error != NativeStringReadError.None)
            throw Broken(error, nameof(NativeString256));

        str = new NativeString256(bytes, length, isWide);
    }

    /// <summary>False where <see cref="Deserialize(ref NativeString256, NetDataReader)"/> throws. The string then stays as it was.</summary>
    public static unsafe bool TryDeserialize(this ref NativeString256 str, NetDataReader reader)
    {
        var bytes = stackalloc byte[NativeString256.Capacity];
        if (Read(reader, bytes, NativeString256.Capacity, out var length, out var isWide) != NativeStringReadError.None)
            return false;

        str = new NativeString256(bytes, length, isWide);
        return true;
    }

    // [byte length][byte form][bytes]. The length counts the bytes on the wire, so an ASCII-only wide string of n
    // characters says n and is n * 2 bytes again once read
    private static unsafe void Write(NetDataWriter writer, byte* bytes, int length, bool isWide)
    {
        if (isWide && IsAscii(bytes, length))
        {
            writer.Put((byte)(length / 2));
            writer.Put((byte)NativeStringWireForm.WideAsAscii);

            for (var i = 0; i < length; i += 2)
                writer.Put(bytes[i]);

            return;
        }

        writer.Put((byte)length);
        writer.Put((byte)(isWide ? NativeStringWireForm.Wide : NativeStringWireForm.Narrow));

        writer.EnsureFit(length);
        fixed (byte* data = writer.Data)
        {
            Buffer.MemoryCopy(bytes, data + writer.Length, length, length);
        }

        writer.SetPosition(writer.Length + length);
    }

    // Every UTF-16 unit below 0x80: the low byte in range and the high byte zero
    private static unsafe bool IsAscii(byte* wide, int length)
    {
        for (var i = 0; i + 1 < length; i += 2)
        {
            if (wide[i] >= 0x80 || wide[i + 1] != 0)
                return false;
        }

        return true;
    }

    private static InvalidOperationException Broken(NativeStringReadError error, string type)
        => new(error switch
        {
            NativeStringReadError.UnknownForm => $"Unknown {type} form",
            NativeStringReadError.PastCapacity => $"A {type} on the wire exceeds its capacity",
            _ => $"The stream ends inside a {type}",
        });

    private static unsafe NativeStringReadError Read(NetDataReader reader, byte* into, int capacity, out int inMemory, out bool isWide)
    {
        inMemory = 0;
        isWide = false;
        if (reader.AvailableBytes < 2)
            return NativeStringReadError.TooShort;

        var length = reader.GetByte();
        var form = (NativeStringWireForm)reader.GetByte();

        if (form > NativeStringWireForm.WideAsAscii)
            return NativeStringReadError.UnknownForm;

        inMemory = form == NativeStringWireForm.WideAsAscii ? length * 2 : length;
        if (inMemory > capacity)
            return NativeStringReadError.PastCapacity;
        if (reader.AvailableBytes < length)
            return NativeStringReadError.TooShort;

        var source = reader.RawData;
        var start = reader.Position;

        if (form == NativeStringWireForm.WideAsAscii)
        {
            for (var i = 0; i < length; i++)
            {
                into[i * 2] = source[start + i];
                into[i * 2 + 1] = 0;
            }
        }
        else
        {
            fixed (byte* from = source)
            {
                Buffer.MemoryCopy(from + start, into, capacity, length);
            }
        }

        reader.SetPosition(start + length);
        isWide = form != NativeStringWireForm.Narrow;
        return NativeStringReadError.None;
    }
}
