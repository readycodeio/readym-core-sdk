using System;
using System.ComponentModel;

namespace ReadyM.Api.Saves.Database;

/// <summary>
/// Writes one row in column order. A wrong type, a null in a NOT NULL column, a column too many or too few throws.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public ref struct RowWriter
{
    private readonly RowBuffer _rows;

    internal RowWriter(RowBuffer rows) => _rows = rows;

    /// <summary>Writes the next column, a Boolean.</summary>
    public void Boolean(bool value) => _rows.WriteInteger(SaveColumnType.Boolean, value ? 1 : 0);

    /// <summary>Writes the next column, an Int16.</summary>
    public void Int16(short value) => _rows.WriteInteger(SaveColumnType.Int16, value);

    /// <summary>Writes the next column, an Int32.</summary>
    public void Int32(int value) => _rows.WriteInteger(SaveColumnType.Int32, value);

    /// <summary>Writes the next column, an Int64.</summary>
    public void Int64(long value) => _rows.WriteInteger(SaveColumnType.Int64, value);

    /// <summary>Writes the next column, a Float32; NaN throws.</summary>
    public void Float32(float value) => _rows.WriteFloat32(value);

    /// <summary>Writes the next column, a Float64; NaN throws.</summary>
    public void Float64(double value) => _rows.WriteFloat64(value);

    /// <summary>Writes the next column, a Guid.</summary>
    public void Guid(Guid value) => _rows.WriteGuid(value);

    /// <summary>Writes the next column, Text.</summary>
    public void Text(string value) => _rows.WriteText(value);

    /// <summary>Writes the next column, Text already in UTF-8.</summary>
    public void Text(ReadOnlySpan<byte> utf8) => _rows.WriteUtf8(SaveColumnType.Text, utf8);

    /// <summary>Writes the next column, Json in UTF-8.</summary>
    public void Json(ReadOnlySpan<byte> utf8) => _rows.WriteUtf8(SaveColumnType.Json, utf8);

    /// <summary>Writes NULL into the next column, which must be nullable.</summary>
    public void Null() => _rows.WriteNull();

    /// <summary>Ends the row; throws unless every column was written.</summary>
    public void End() => _rows.EndRow();

    /// <summary>
    /// A JSON writer for the next column, a Json one; <see cref="EndJson"/> stores what it holds. Any other write before
    /// then throws.
    /// </summary>
    public ISaveWriter BeginJson() => _rows.BeginJson();

    /// <summary>Stores what the writer of <see cref="BeginJson"/> holds into the column.</summary>
    public void EndJson() => _rows.EndJson();

    /// <summary>
    /// A writer that takes exactly one scalar into the next column, converted to the column's type; a value that does
    /// not fit, a second value or any structure throws.
    /// </summary>
    public ISaveWriter ScalarColumn() => _rows.BeginScalarColumn();

    /// <summary>Ends the column of <see cref="ScalarColumn"/>; throws unless one value was written.</summary>
    public void EndScalarColumn() => _rows.EndScalarColumn();
}
