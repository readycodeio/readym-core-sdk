using System;
using System.ComponentModel;
using System.Text;
using ReadyM.Api.Saves.Json;

namespace ReadyM.Api.Saves.Database;

/// <summary>
/// The rows of one table: filled on one thread, read on another, never both at once. Kept and cleared between saves,
/// so a snapshot allocates only when it grows.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class RowBuffer
{
    private const int InitialRows = 16;

    private readonly ColumnDescriptor[] _columns;
    private readonly int[] _firstSlot;     // of each column within a row
    private readonly int _slotsPerRow;

    private long[] _slots;      // Count x slots per row: integers, float bits, guid in two slots, text offset+length
    private byte[] _utf8;       // text and JSON of every row
    private int _utf8Length;
    private bool[] _nulls;      // Count x columns
    private int _openColumn = -1;   // next column of the row being written; -1 when no row is open
    private OpenColumnKind _writing = OpenColumnKind.None;   // a column of _openColumn held open by BeginJson / ScalarColumn
    private OpenColumnKind _reading = OpenColumnKind.None;
    private int _readingColumn;
    private JsonSaveWriter? _jsonWriter;
    private JsonSaveReader? _jsonReader;
    private RowScalarColumnWriter? _scalarWriter;
    private RowScalarColumnReader? _scalarReader;

    /// <summary>Creates an empty buffer for the table's rows.</summary>
    public RowBuffer(TableDescriptor table)
    {
        Table = table;
        _columns = new ColumnDescriptor[table.Columns.Count];
        _firstSlot = new int[_columns.Length];
        for (var i = 0; i < _columns.Length; i++)
        {
            _columns[i] = table.Columns[i];
            _firstSlot[i] = _slotsPerRow;
            _slotsPerRow += _columns[i].Type is SaveColumnType.Guid or SaveColumnType.Text or SaveColumnType.Json ? 2 : 1;
        }

        _slots = new long[InitialRows * _slotsPerRow];
        _nulls = new bool[InitialRows * _columns.Length];
        _utf8 = new byte[1024];
    }

    /// <summary>The table these rows belong to.</summary>
    public TableDescriptor Table { get; }

    /// <summary>How many rows have been ended.</summary>
    public int Count { get; private set; }

    /// <summary>Starts a row; throws while the previous row is not ended.</summary>
    public RowWriter AddRow()
    {
        if (_openColumn != -1)
            throw new InvalidOperationException($"Row {Count} of '{Table.Name}' is not ended.");

        if ((Count + 1) * _slotsPerRow > _slots.Length)
        {
            Array.Resize(ref _slots, _slots.Length * 2);
            Array.Resize(ref _nulls, _nulls.Length * 2);
        }

        _openColumn = 0;
        return new RowWriter(this);
    }

    /// <summary>Reads an ended row.</summary>
    public RowReader ReadRow(int row)
    {
        CheckRow(row);
        return new RowReader(this, row);
    }

    /// <summary>Removes every row and keeps the capacity.</summary>
    public void Clear()
    {
        Count = 0;
        _utf8Length = 0;
        _openColumn = -1;
        _writing = OpenColumnKind.None;
        _reading = OpenColumnKind.None;
    }

    /// <summary>Whether the value is NULL.</summary>
    public bool IsNull(int row, int column)
    {
        CheckCell(row, column);
        return _nulls[row * _columns.Length + column];
    }

    /// <summary>A Boolean (0 or 1), Int16, Int32 or Int64 value.</summary>
    public long GetInt64(int row, int column)
    {
        CheckValue(row, column, IsInteger(_columns[CheckCell(row, column)].Type), "an integer");
        return _slots[row * _slotsPerRow + _firstSlot[column]];
    }

    /// <summary>A Float32 value.</summary>
    public float GetFloat32(int row, int column)
    {
        CheckValue(row, column, _columns[CheckCell(row, column)].Type == SaveColumnType.Float32, "a Float32");
        return BitsToFloat((int)_slots[row * _slotsPerRow + _firstSlot[column]]);
    }

    /// <summary>A Float64 value.</summary>
    public double GetFloat64(int row, int column)
    {
        CheckValue(row, column, _columns[CheckCell(row, column)].Type == SaveColumnType.Float64, "a Float64");
        return BitConverter.Int64BitsToDouble(_slots[row * _slotsPerRow + _firstSlot[column]]);
    }

    /// <summary>A Guid value.</summary>
    public Guid GetGuid(int row, int column)
    {
        CheckValue(row, column, _columns[CheckCell(row, column)].Type == SaveColumnType.Guid, "a Guid");
        return ReadGuid(row * _slotsPerRow + _firstSlot[column]);
    }

    /// <summary>A Text or Json value, as UTF-8.</summary>
    public ReadOnlySpan<byte> GetUtf8(int row, int column)
    {
        var type = _columns[CheckCell(row, column)].Type;
        CheckValue(row, column, type is SaveColumnType.Text or SaveColumnType.Json, "Text or Json");
        var slot = row * _slotsPerRow + _firstSlot[column];
        return new ReadOnlySpan<byte>(_utf8, (int)_slots[slot], (int)_slots[slot + 1]);
    }

    internal void WriteInteger(SaveColumnType type, long value) => _slots[NextSlot(type)] = value;

    internal void WriteFloat32(float value)
    {
        CheckNotNaN(float.IsNaN(value));
        _slots[NextSlot(SaveColumnType.Float32)] = FloatToBits(value);
    }

    internal void WriteFloat64(double value)
    {
        CheckNotNaN(double.IsNaN(value));
        _slots[NextSlot(SaveColumnType.Float64)] = BitConverter.DoubleToInt64Bits(value);
    }

    internal unsafe void WriteGuid(Guid value)
    {
        var slot = NextSlot(SaveColumnType.Guid);
        fixed (long* p = &_slots[slot])
            *(Guid*)p = value;
    }

    internal void WriteText(string value)
    {
        var length = Encoding.UTF8.GetByteCount(value);
        var slot = NextSlot(SaveColumnType.Text);
        var offset = ReserveUtf8(length);
        Encoding.UTF8.GetBytes(value, 0, value.Length, _utf8, offset);
        _slots[slot] = offset;
        _slots[slot + 1] = length;
    }

    internal void WriteUtf8(SaveColumnType type, ReadOnlySpan<byte> utf8)
    {
        var slot = NextSlot(type);
        var offset = ReserveUtf8(utf8.Length);
        utf8.CopyTo(new Span<byte>(_utf8, offset, utf8.Length));
        _slots[slot] = offset;
        _slots[slot + 1] = utf8.Length;
    }

    internal void WriteNull()
    {
        var column = CheckNextColumn();
        if (!_columns[column].Nullable)
            throw new InvalidOperationException($"Column '{_columns[column].Name}' of '{Table.Name}' is NOT NULL.");
        _nulls[Count * _columns.Length + column] = true;
        _openColumn++;
    }

    internal ISaveWriter BeginJson()
    {
        var column = CheckNextColumn();
        if (_columns[column].Type != SaveColumnType.Json)
            throw new InvalidOperationException($"Column '{_columns[column].Name}' of '{Table.Name}' is {_columns[column].Type}, not Json.");

        _jsonWriter ??= new JsonSaveWriter();
        _jsonWriter.Reset();
        _writing = OpenColumnKind.Json;
        return _jsonWriter;
    }

    internal void EndJson()
    {
        if (_writing != OpenColumnKind.Json)
            throw new InvalidOperationException($"No JSON column of '{Table.Name}' is open.");

        var name = _columns[_openColumn].Name;
        if (_jsonWriter!.Depth != 0)
            throw new InvalidOperationException($"Column '{name}' of '{Table.Name}': the JSON value is not closed.");
        var json = _jsonWriter.Written;
        if (json.Length == 0)
            throw new InvalidOperationException($"Column '{name}' of '{Table.Name}': no JSON value was written.");

        _writing = OpenColumnKind.None;
        WriteUtf8(SaveColumnType.Json, json);
    }

    internal ISaveWriter BeginScalarColumn()
    {
        var column = CheckNextColumn();
        CheckHoldsScalars(column);
        _scalarWriter ??= new RowScalarColumnWriter(this);
        _scalarWriter.Start(_columns[column]);
        _writing = OpenColumnKind.Scalar;
        return _scalarWriter;
    }

    internal void EndScalarColumn()
    {
        if (_writing != OpenColumnKind.Scalar)
            throw new InvalidOperationException($"No scalar column of '{Table.Name}' is open.");

        _writing = OpenColumnKind.None;
        _scalarWriter!.WriteToColumn();
    }

    internal ISaveReader BeginJsonRead(int row, int column)
    {
        CheckReadColumn(column);
        CheckValue(row, column, _columns[column].Type == SaveColumnType.Json, "Json");

        var slot = row * _slotsPerRow + _firstSlot[column];
        _jsonReader?.Dispose();
        _jsonReader = new JsonSaveReader(new ReadOnlyMemory<byte>(_utf8, (int)_slots[slot], (int)_slots[slot + 1]));
        _reading = OpenColumnKind.Json;
        _readingColumn = column;
        return _jsonReader;
    }

    internal void EndJsonRead()
    {
        if (_reading != OpenColumnKind.Json)
            throw new InvalidOperationException($"No JSON column of '{Table.Name}' is open.");
        _reading = OpenColumnKind.None;
    }

    internal ISaveReader BeginScalarColumnRead(int row, int column)
    {
        CheckReadColumn(column);
        CheckHoldsScalars(column);
        CheckValue(row, column, true, _columns[column].Type.ToString());

        _scalarReader ??= new RowScalarColumnReader(this);
        _scalarReader.Start(row, column, _columns[column]);
        _reading = OpenColumnKind.Scalar;
        _readingColumn = column;
        return _scalarReader;
    }

    internal void EndScalarColumnRead()
    {
        if (_reading != OpenColumnKind.Scalar)
            throw new InvalidOperationException($"No scalar column of '{Table.Name}' is open.");
        _scalarReader!.CheckRead();
        _reading = OpenColumnKind.None;
    }

    internal string GetText(int row, int column)
    {
        var slot = row * _slotsPerRow + _firstSlot[column];
        return ReadText(slot);
    }

    internal void EndRow()
    {
        if (_openColumn != _columns.Length)
        {
            throw new InvalidOperationException(
                $"Row {Count} of '{Table.Name}' ends before column '{_columns[_openColumn].Name}'.");
        }

        Count++;
        _openColumn = -1;
    }

    // The reader's checks: same rules as writing, by a cursor the reader keeps.
    internal int ReadSlot(int row, int column, SaveColumnType type)
    {
        CheckReadColumn(column);
        CheckValue(row, column, _columns[column].Type == type, type.ToString());
        return row * _slotsPerRow + _firstSlot[column];
    }

    internal int ReadUtf8Slot(int row, int column)
    {
        CheckReadColumn(column);
        CheckValue(row, column, _columns[column].Type is SaveColumnType.Text or SaveColumnType.Json, "Text or Json");
        return row * _slotsPerRow + _firstSlot[column];
    }

    internal long ReadInteger(int slot) => _slots[slot];

    internal float ReadFloat32(int slot) => BitsToFloat((int)_slots[slot]);

    internal double ReadFloat64(int slot) => BitConverter.Int64BitsToDouble(_slots[slot]);

    internal unsafe Guid ReadGuid(int slot)
    {
        fixed (long* p = &_slots[slot])
            return *(Guid*)p;
    }

    internal ReadOnlySpan<byte> ReadUtf8(int slot) => new(_utf8, (int)_slots[slot], (int)_slots[slot + 1]);

    internal string ReadText(int slot) => Encoding.UTF8.GetString(_utf8, (int)_slots[slot], (int)_slots[slot + 1]);

    internal bool ReadIsNull(int row, int column)
    {
        CheckReadColumn(column);
        return _nulls[row * _columns.Length + column];
    }

    internal void ReadNull(int row, int column)
    {
        if (!ReadIsNull(row, column))
            throw new InvalidOperationException($"Column '{_columns[column].Name}' of '{Table.Name}' is not NULL in row {row}.");
    }

    private int NextSlot(SaveColumnType type)
    {
        var column = CheckNextColumn();
        var descriptor = _columns[column];
        if (descriptor.Type != type)
            throw new InvalidOperationException($"Column '{descriptor.Name}' of '{Table.Name}' is {descriptor.Type}, not {type}.");
        _nulls[Count * _columns.Length + column] = false;
        _openColumn++;
        return Count * _slotsPerRow + _firstSlot[column];
    }

    // SQLite cannot store NaN (it binds it as NULL), so no database gets one.
    private void CheckNotNaN(bool isNaN)
    {
        if (isNaN)
        {
            var column = CheckNextColumn();
            throw new InvalidOperationException($"Column '{_columns[column].Name}' of '{Table.Name}': NaN is not saved.");
        }
    }

    private int CheckNextColumn()
    {
        if (_openColumn == -1)
            throw new InvalidOperationException($"No row of '{Table.Name}' is open.");
        if (_writing != OpenColumnKind.None)
            throw OpenColumn(_openColumn, _writing);
        if (_openColumn == _columns.Length)
            throw new InvalidOperationException($"Table '{Table.Name}' has {_columns.Length} columns; the row is full.");
        return _openColumn;
    }

    private void CheckReadColumn(int column)
    {
        if (_reading != OpenColumnKind.None)
            throw OpenColumn(_readingColumn, _reading);
        if (column >= _columns.Length)
            throw new InvalidOperationException($"Table '{Table.Name}' has {_columns.Length} columns; the row is read to the end.");
    }

    private InvalidOperationException OpenColumn(int column, OpenColumnKind kind) => kind switch
    {
        OpenColumnKind.Json => new($"Column '{_columns[column].Name}' of '{Table.Name}' is open as JSON until EndJson."),
        OpenColumnKind.Scalar => new($"Column '{_columns[column].Name}' of '{Table.Name}' is open as a scalar column until EndScalarColumn."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No column is open."),
    };

    private void CheckHoldsScalars(int column)
    {
        if (_columns[column].Type is SaveColumnType.Guid or SaveColumnType.Json)
            throw new InvalidOperationException($"Column '{_columns[column].Name}' of '{Table.Name}' is {_columns[column].Type}, which holds no scalar.");
    }

    private int ReserveUtf8(int length)
    {
        if (_utf8Length + length > _utf8.Length)
            Array.Resize(ref _utf8, Math.Max(_utf8.Length * 2, _utf8Length + length));
        var offset = _utf8Length;
        _utf8Length += length;
        return offset;
    }

    private void CheckRow(int row)
    {
        if ((uint)row >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(row), row, $"'{Table.Name}' has {Count} rows.");
    }

    private int CheckCell(int row, int column)
    {
        CheckRow(row);
        if ((uint)column >= (uint)_columns.Length)
            throw new ArgumentOutOfRangeException(nameof(column), column, $"'{Table.Name}' has {_columns.Length} columns.");
        return column;
    }

    private void CheckValue(int row, int column, bool typeMatches, string expected)
    {
        var descriptor = _columns[column];
        if (!typeMatches)
            throw new InvalidOperationException($"Column '{descriptor.Name}' of '{Table.Name}' is {descriptor.Type}, not {expected}.");
        if (_nulls[row * _columns.Length + column])
            throw new InvalidOperationException($"Column '{descriptor.Name}' of '{Table.Name}' is NULL in row {row}.");
    }

    private enum OpenColumnKind
    {
        None = 1,
        Json = 2,
        Scalar = 3,
    }

    private static bool IsInteger(SaveColumnType type)
        => type is SaveColumnType.Boolean or SaveColumnType.Int16 or SaveColumnType.Int32 or SaveColumnType.Int64;

    private static unsafe long FloatToBits(float value) => *(int*)&value;

    private static unsafe float BitsToFloat(int bits) => *(float*)&bits;
}
