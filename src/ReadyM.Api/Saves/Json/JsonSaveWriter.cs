using System;
using System.IO;
using System.Text.Json;

namespace ReadyM.Api.Saves.Json;

internal sealed class JsonSaveWriter : ISaveEncoder
{
    private readonly MemoryStream _buffer = new();
    private readonly Utf8JsonWriter _writer;

    public JsonSaveWriter(bool indented = false)
        => _writer = new Utf8JsonWriter(_buffer, new JsonWriterOptions { Indented = indented });

    public byte[] ToBytes()
    {
        _writer.Flush();
        return _buffer.ToArray();
    }

    /// <summary>What was written since the last <see cref="Reset"/>, without a copy; valid until the next write.</summary>
    public ReadOnlySpan<byte> Written
    {
        get
        {
            _writer.Flush();
            return new ReadOnlySpan<byte>(_buffer.GetBuffer(), 0, (int)_buffer.Length);
        }
    }

    /// <summary>How many objects and arrays are open.</summary>
    public int Depth => _writer.CurrentDepth;

    /// <summary>Empties the writer for the next value.</summary>
    public void Reset()
    {
        _writer.Flush();
        _buffer.SetLength(0);
        _writer.Reset(_buffer);
    }

    public void Dispose()
    {
        _writer.Dispose();
        _buffer.Dispose();
    }

    public void BeginObject() => _writer.WriteStartObject();
    public void EndObject() => _writer.WriteEndObject();

    public void BeginArray(int count) => _writer.WriteStartArray();
    public void EndArray() => _writer.WriteEndArray();

    public void Name(string name) => _writer.WritePropertyName(name);

    public void Write(bool value) => _writer.WriteBooleanValue(value);
    public void Write(byte value) => _writer.WriteNumberValue(value);
    public void Write(sbyte value) => _writer.WriteNumberValue(value);
    public void Write(short value) => _writer.WriteNumberValue(value);
    public void Write(ushort value) => _writer.WriteNumberValue(value);
    public void Write(int value) => _writer.WriteNumberValue(value);
    public void Write(uint value) => _writer.WriteNumberValue(value);
    public void Write(long value) => _writer.WriteNumberValue(value);
    public void Write(ulong value) => _writer.WriteNumberValue(value);
    public void Write(float value) => _writer.WriteNumberValue(value);
    public void Write(double value) => _writer.WriteNumberValue(value);
    public void Write(string value) => _writer.WriteStringValue(value);
}
