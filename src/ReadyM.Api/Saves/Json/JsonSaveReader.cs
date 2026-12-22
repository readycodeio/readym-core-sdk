using System.Collections.Generic;
using System;
using System.Text.Json;

namespace ReadyM.Api.Saves.Json;

internal sealed class JsonSaveReader : ISaveDecoder
{
    private abstract class Frame;

    private sealed class ObjectFrame(JsonElement obj) : Frame
    {
        public readonly JsonElement Object = obj;
    }

    private sealed class ArrayFrame(JsonElement.ArrayEnumerator enumerator) : Frame
    {
        public JsonElement.ArrayEnumerator Enumerator = enumerator;
    }

    private readonly JsonDocument _document;
    private readonly Stack<Frame> _frames = [];
    private JsonElement _current;

    public JsonSaveReader(ReadOnlyMemory<byte> utf8Json)
    {
        _document = JsonDocument.Parse(utf8Json);
        _current = _document.RootElement;
    }

    public void Rewind()
    {
        _frames.Clear();
        _current = _document.RootElement;
    }

    // JSON is addressed by name: the next Name or HasMoreElements call moves past the value on its own.
    public void SkipValue()
    {
    }

    public void Dispose() => _document.Dispose();

    public void BeginObject() => _frames.Push(new ObjectFrame(_current));

    public bool TryBeginObject()
    {
        if (_current.ValueKind != JsonValueKind.Object)
            return false;

        BeginObject();
        return true;
    }

    public void EndObject() => _frames.Pop();

    public void BeginArray() => _frames.Push(new ArrayFrame(_current.EnumerateArray()));
    public void EndArray() => _frames.Pop();

    public bool HasMoreElements()
    {
        var frame = (ArrayFrame)_frames.Peek();
        if (!frame.Enumerator.MoveNext())
            return false;

        _current = frame.Enumerator.Current;
        return true;
    }

    public void Name(string name)
    {
        var frame = (ObjectFrame)_frames.Peek();
        _current = frame.Object.GetProperty(name);
    }

    public bool TryName(string name)
    {
        var frame = (ObjectFrame)_frames.Peek();
        if (frame.Object.TryGetProperty(name, out var value))
        {
            _current = value;
            return true;
        }

        return false;
    }

    public bool ReadBool() => _current.GetBoolean();
    public byte ReadByte() => _current.GetByte();
    public sbyte ReadSByte() => _current.GetSByte();
    public short ReadShort() => _current.GetInt16();
    public ushort ReadUShort() => _current.GetUInt16();
    public int ReadInt() => _current.GetInt32();
    public uint ReadUInt() => _current.GetUInt32();
    public long ReadLong() => _current.GetInt64();
    public ulong ReadULong() => _current.GetUInt64();
    public float ReadFloat() => _current.GetSingle();
    public double ReadDouble() => _current.GetDouble();
    public string ReadString() => _current.GetString() ?? string.Empty;
}
