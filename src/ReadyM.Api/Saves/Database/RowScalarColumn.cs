using System;
using System.Globalization;

namespace ReadyM.Api.Saves.Database;

/// <summary>
/// One typed column taken as an <see cref="ISaveWriter"/>, so a type's own save code fills it: exactly one scalar, stored
/// when the column ends. Owned and reused by a <see cref="RowBuffer"/>.
/// </summary>
internal sealed class RowScalarColumnWriter(RowBuffer rows) : ISaveWriter
{
    private ColumnDescriptor _column;
    private ScalarKind _kind;
    private decimal _integer;   // every integer type fits, ulong included
    private double _float;
    private string _text = string.Empty;
    private bool _boolean;
    private bool _written;

    public void Start(ColumnDescriptor column)
    {
        _column = column;
        _written = false;
    }

    public void Write(bool value) => Take(ScalarKind.Boolean).Boolean(value);
    public void Write(byte value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(sbyte value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(short value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(ushort value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(int value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(uint value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(long value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(ulong value) => Take(ScalarKind.Integer).Integer(value);
    public void Write(float value) => Take(ScalarKind.Float32).Float(value);
    public void Write(double value) => Take(ScalarKind.Float64).Float(value);
    public void Write(string value) => Take(ScalarKind.Text).Text(value);

    public void BeginObject() => throw NotOneScalar("an object");
    public void EndObject() => throw NotOneScalar("an object");
    public void BeginArray(int count) => throw NotOneScalar("an array");
    public void EndArray() => throw NotOneScalar("an array");
    public void Name(string name) => throw NotOneScalar("a name");

    /// <summary>Stores the value into the row's next column, converted to its type.</summary>
    public void WriteToColumn()
    {
        if (!_written)
            throw new InvalidOperationException($"{Column} takes exactly one scalar; none was written.");

        var row = new RowWriter(rows);
        switch (_column.Type, _kind)
        {
            case (SaveColumnType.Boolean, ScalarKind.Boolean): row.Boolean(_boolean); break;
            case (SaveColumnType.Int16, ScalarKind.Integer): row.Int16((short)Fit(short.MinValue, short.MaxValue)); break;
            case (SaveColumnType.Int32, ScalarKind.Integer): row.Int32((int)Fit(int.MinValue, int.MaxValue)); break;
            case (SaveColumnType.Int64, ScalarKind.Integer): row.Int64((long)Fit(long.MinValue, long.MaxValue)); break;
            case (SaveColumnType.Float32, ScalarKind.Float32): row.Float32((float)_float); break;
            case (SaveColumnType.Float64, ScalarKind.Float64): row.Float64(_float); break;
            case (SaveColumnType.Text, ScalarKind.Text): row.Text(_text); break;
            default: throw new InvalidOperationException($"{Column} is {_column.Type}, not {_kind}.");
        }
    }

    private string Column => $"Column '{_column.Name}' of '{rows.Table.Name}'";

    private RowScalarColumnWriter Take(ScalarKind kind)
    {
        if (_written)
            throw new InvalidOperationException($"{Column} takes exactly one scalar; a second one was written.");
        _written = true;
        _kind = kind;
        return this;
    }

    private void Boolean(bool value) => _boolean = value;
    private void Integer(decimal value) => _integer = value;
    private void Float(double value) => _float = value;
    private void Text(string value) => _text = value;

    private decimal Fit(decimal min, decimal max)
    {
        if (_integer < min || _integer > max)
            throw new InvalidOperationException($"{Column} is {_column.Type}; {_integer.ToString(CultureInfo.InvariantCulture)} does not fit.");
        return _integer;
    }

    private InvalidOperationException NotOneScalar(string what)
        => new($"{Column} takes exactly one scalar, not {what}.");
}

/// <summary>One typed column taken as an <see cref="ISaveReader"/> of exactly one scalar. Owned and reused by a <see cref="RowBuffer"/>.</summary>
internal sealed class RowScalarColumnReader(RowBuffer rows) : ISaveReader
{
    private int _row;
    private int _columnIndex;
    private ColumnDescriptor _column;
    private bool _read;

    public void Start(int row, int column, ColumnDescriptor descriptor)
    {
        _row = row;
        _columnIndex = column;
        _column = descriptor;
        _read = false;
    }

    /// <summary>Throws unless the one value was read.</summary>
    public void CheckRead()
    {
        if (!_read)
            throw new InvalidOperationException($"{Column} holds exactly one scalar; it was not read.");
    }

    public bool ReadBool()
    {
        Take(_column.Type == SaveColumnType.Boolean, "Boolean");
        return rows.GetInt64(_row, _columnIndex) != 0;
    }

    public byte ReadByte() => (byte)Integer("Byte", byte.MinValue, byte.MaxValue);
    public sbyte ReadSByte() => (sbyte)Integer("SByte", sbyte.MinValue, sbyte.MaxValue);
    public short ReadShort() => (short)Integer("Int16", short.MinValue, short.MaxValue);
    public ushort ReadUShort() => (ushort)Integer("UInt16", ushort.MinValue, ushort.MaxValue);
    public int ReadInt() => (int)Integer("Int32", int.MinValue, int.MaxValue);
    public uint ReadUInt() => (uint)Integer("UInt32", uint.MinValue, uint.MaxValue);
    public long ReadLong() => (long)Integer("Int64", long.MinValue, long.MaxValue);
    public ulong ReadULong() => (ulong)Integer("UInt64", ulong.MinValue, ulong.MaxValue);

    public float ReadFloat()
    {
        Take(_column.Type == SaveColumnType.Float32, "Float32");
        return rows.GetFloat32(_row, _columnIndex);
    }

    public double ReadDouble()
    {
        Take(_column.Type == SaveColumnType.Float64, "Float64");
        return rows.GetFloat64(_row, _columnIndex);
    }

    public string ReadString()
    {
        Take(_column.Type == SaveColumnType.Text, "Text");
        return rows.GetText(_row, _columnIndex);
    }

    public bool TryBeginObject() => false;

    public void BeginObject() => throw NotOneScalar("an object");
    public void EndObject() => throw NotOneScalar("an object");
    public void BeginArray() => throw NotOneScalar("an array");
    public bool HasMoreElements() => throw NotOneScalar("an array");
    public void EndArray() => throw NotOneScalar("an array");
    public void Name(string name) => throw NotOneScalar("a name");
    public bool TryName(string name) => throw NotOneScalar("a name");

    private string Column => $"Column '{_column.Name}' of '{rows.Table.Name}'";

    private decimal Integer(string target, decimal min, decimal max)
    {
        Take(_column.Type is SaveColumnType.Int16 or SaveColumnType.Int32 or SaveColumnType.Int64, target);
        decimal value = rows.GetInt64(_row, _columnIndex);
        if (value < min || value > max)
            throw new InvalidOperationException(
                $"{Column} holds {value.ToString(CultureInfo.InvariantCulture)}, which does not fit a {target}.");
        return value;
    }

    private void Take(bool columnFits, string target)
    {
        if (_read)
            throw new InvalidOperationException($"{Column} holds exactly one scalar; it was read already.");
        if (!columnFits)
            throw new InvalidOperationException($"{Column} is {_column.Type}, not {target}.");
        _read = true;
    }

    private InvalidOperationException NotOneScalar(string what)
        => new($"{Column} holds exactly one scalar, not {what}.");
}

/// <summary>What a scalar column writer was given.</summary>
internal enum ScalarKind
{
    Boolean = 1,
    Integer = 2,
    Float32 = 3,
    Float64 = 4,
    Text = 5,
}
