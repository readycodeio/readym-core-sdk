using System;
using System.ComponentModel;

namespace ReadyM.Api.Saves.Database;

/// <summary>Reads one row in column order, with the same checks as <see cref="RowWriter"/>.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public ref struct RowReader
{
    private readonly RowBuffer _rows;
    private readonly int _row;
    private int _column;

    internal RowReader(RowBuffer rows, int row)
    {
        _rows = rows;
        _row = row;
    }

    /// <summary>Reads the next column, a Boolean.</summary>
    public bool Boolean() => _rows.ReadInteger(Next(SaveColumnType.Boolean)) != 0;

    /// <summary>Reads the next column, an Int16.</summary>
    public short Int16() => (short)_rows.ReadInteger(Next(SaveColumnType.Int16));

    /// <summary>Reads the next column, an Int32.</summary>
    public int Int32() => (int)_rows.ReadInteger(Next(SaveColumnType.Int32));

    /// <summary>Reads the next column, an Int64.</summary>
    public long Int64() => _rows.ReadInteger(Next(SaveColumnType.Int64));

    /// <summary>Reads the next column, a Float32.</summary>
    public float Float32() => _rows.ReadFloat32(Next(SaveColumnType.Float32));

    /// <summary>Reads the next column, a Float64.</summary>
    public double Float64() => _rows.ReadFloat64(Next(SaveColumnType.Float64));

    /// <summary>Reads the next column, a Guid.</summary>
    public Guid Guid() => _rows.ReadGuid(Next(SaveColumnType.Guid));

    /// <summary>Reads the next column, Text or Json, as UTF-8.</summary>
    public ReadOnlySpan<byte> Utf8()
    {
        var slot = _rows.ReadUtf8Slot(_row, _column);
        _column++;
        return _rows.ReadUtf8(slot);
    }

    /// <summary>Reads the next column, Text.</summary>
    public string Text() => _rows.ReadText(Next(SaveColumnType.Text));

    /// <summary>Whether the next column is NULL, without moving.</summary>
    public bool IsNull() => _rows.ReadIsNull(_row, _column);

    /// <summary>Reads the next column, which must be NULL.</summary>
    public void Null()
    {
        _rows.ReadNull(_row, _column);
        _column++;
    }

    private int Next(SaveColumnType type)
    {
        var slot = _rows.ReadSlot(_row, _column, type);
        _column++;
        return slot;
    }
}
