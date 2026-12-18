using System.Text;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Tests.Saves.Database;

public sealed class RowBufferTests
{
    private static readonly TableDescriptor EveryType = new("c_every_type",
        [new ColumnDescriptor("id", SaveColumnType.Int64, nullable: false)],
        [
            new ColumnDescriptor("flag", SaveColumnType.Boolean, nullable: false),
            new ColumnDescriptor("small", SaveColumnType.Int16, nullable: false),
            new ColumnDescriptor("medium", SaveColumnType.Int32, nullable: false),
            new ColumnDescriptor("single", SaveColumnType.Float32, nullable: false),
            new ColumnDescriptor("double", SaveColumnType.Float64, nullable: false),
            new ColumnDescriptor("name", SaveColumnType.Text, nullable: false),
            new ColumnDescriptor("owner", SaveColumnType.Guid, nullable: true),
            new ColumnDescriptor("effects", SaveColumnType.Json, nullable: false),
        ]);

    private static readonly Guid Owner = new("00112233-4455-6677-8899-aabbccddeeff");
    private const string NonAscii = "zażółć gęślą jaźń 漢字 😀";
    private static readonly byte[] JsonUtf8 = Encoding.UTF8.GetBytes("{\"a\":[1,2]}");

    [Fact]
    public void EveryType_WrittenThenRead_IsTheSame()
    {
        var rows = new RowBuffer(EveryType);

        var first = rows.AddRow();
        first.Int64(long.MinValue);
        first.Boolean(true);
        first.Int16(short.MinValue);
        first.Int32(int.MaxValue);
        first.Float32(float.Epsilon);
        first.Float64(-0.0);
        first.Text(NonAscii);
        first.Guid(Owner);
        first.Json(JsonUtf8);
        first.End();

        var second = rows.AddRow();
        second.Int64(long.MaxValue);
        second.Boolean(false);
        second.Int16(short.MaxValue);
        second.Int32(int.MinValue);
        second.Float32(float.MaxValue);
        second.Float64(double.MinValue);
        second.Text(""u8);
        second.Null();
        second.Json("[]"u8);
        second.End();

        Assert.Equal(2, rows.Count);

        var a = rows.ReadRow(0);
        Assert.Equal(long.MinValue, a.Int64());
        Assert.True(a.Boolean());
        Assert.Equal(short.MinValue, a.Int16());
        Assert.Equal(int.MaxValue, a.Int32());
        Assert.Equal(BitConverter.SingleToInt32Bits(float.Epsilon), BitConverter.SingleToInt32Bits(a.Float32()));
        Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(a.Float64()));
        Assert.Equal(NonAscii, a.Text());
        Assert.False(a.IsNull());
        Assert.Equal(Owner, a.Guid());
        Assert.Equal(JsonUtf8, a.Utf8().ToArray());

        var b = rows.ReadRow(1);
        Assert.Equal(long.MaxValue, b.Int64());
        Assert.False(b.Boolean());
        Assert.Equal(short.MaxValue, b.Int16());
        Assert.Equal(int.MinValue, b.Int32());
        Assert.Equal(float.MaxValue, b.Float32());
        Assert.Equal(double.MinValue, b.Float64());
        Assert.Equal("", b.Text());
        Assert.True(b.IsNull());
        Assert.True(b.IsNull());   // does not move
        b.Null();
        Assert.Equal("[]"u8.ToArray(), b.Utf8().ToArray());

        // The getters the dialects' write paths use, by position.
        Assert.Equal(long.MinValue, rows.GetInt64(0, 0));
        Assert.Equal(1, rows.GetInt64(0, 1));
        Assert.Equal(0, rows.GetInt64(1, 1));
        Assert.Equal(short.MinValue, rows.GetInt64(0, 2));
        Assert.Equal(int.MinValue, rows.GetInt64(1, 3));
        Assert.Equal(float.MaxValue, rows.GetFloat32(1, 4));
        Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(rows.GetFloat64(0, 5)));
        Assert.Equal(Encoding.UTF8.GetBytes(NonAscii), rows.GetUtf8(0, 6).ToArray());
        Assert.Equal(0, rows.GetUtf8(1, 6).Length);
        Assert.Equal(Owner, rows.GetGuid(0, 7));
        Assert.False(rows.IsNull(0, 7));
        Assert.True(rows.IsNull(1, 7));
        Assert.Equal(JsonUtf8, rows.GetUtf8(0, 8).ToArray());
    }

    [Fact]
    public void NaN_Throws_OnEveryDatabase()
    {
        var rows = new RowBuffer(EveryType);

        var single = Assert.Throws<InvalidOperationException>(() =>
        {
            var row = rows.AddRow();
            WriteUpTo(ref row, column: 4);
            row.Float32(float.NaN);
        });
        Assert.Contains("NaN", single.Message);
        Assert.Contains("'single'", single.Message);

        rows.Clear();
        var @double = Assert.Throws<InvalidOperationException>(() =>
        {
            var row = rows.AddRow();
            WriteUpTo(ref row, column: 5);
            row.Float64(double.NaN);
        });
        Assert.Contains("NaN", @double.Message);
        Assert.Contains("'double'", @double.Message);

        rows.Clear();
        var infinities = rows.AddRow();
        WriteUpTo(ref infinities, column: 4);
        infinities.Float32(float.NegativeInfinity);
        infinities.Float64(double.PositiveInfinity);
        infinities.Text("n"u8);
        infinities.Null();
        infinities.Json("{}"u8);
        infinities.End();
        Assert.Equal(float.NegativeInfinity, rows.GetFloat32(0, 4));
        Assert.Equal(double.PositiveInfinity, rows.GetFloat64(0, 5));
    }

    [Fact]
    public void AddRow_WhileARowIsOpen_Throws()
    {
        var rows = new RowBuffer(EveryType);
        var row = rows.AddRow();
        row.Int64(1);

        Assert.Throws<InvalidOperationException>(() => rows.AddRow());
        Assert.Equal(0, rows.Count);
    }

    [Fact]
    public void WrongType_Throws()
    {
        var rows = new RowBuffer(EveryType);

        var write = Assert.Throws<InvalidOperationException>(() => rows.AddRow().Int32(1));
        Assert.Contains("'id'", write.Message);
        Assert.Contains("Int64", write.Message);

        rows.Clear();
        var json = Assert.Throws<InvalidOperationException>(() =>
        {
            var row = rows.AddRow();
            WriteUpTo(ref row, column: 8);
            row.Text("not json");
        });
        Assert.Contains("'effects'", json.Message);

        rows.Clear();
        FillRow(rows, 1);
        var read = Assert.Throws<InvalidOperationException>(() => rows.ReadRow(0).Int32());
        Assert.Contains("'id'", read.Message);
        Assert.Throws<InvalidOperationException>(() => rows.GetFloat64(0, 0));
        Assert.Throws<InvalidOperationException>(() => rows.GetInt64(0, 4));
        Assert.Throws<InvalidOperationException>(() => rows.GetUtf8(0, 7));
        Assert.Throws<InvalidOperationException>(() => rows.GetGuid(0, 6));
    }

    [Fact]
    public void Null_InANotNullColumn_Throws()
    {
        var rows = new RowBuffer(EveryType);

        var error = Assert.Throws<InvalidOperationException>(() => rows.AddRow().Null());
        Assert.Contains("'id'", error.Message);

        rows.Clear();
        FillRow(rows, 1);
        Assert.Throws<InvalidOperationException>(() => rows.ReadRow(0).Null());   // reading a value as NULL
    }

    [Fact]
    public void End_WithAColumnMissing_Throws()
    {
        var rows = new RowBuffer(EveryType);

        var missing = Assert.Throws<InvalidOperationException>(() =>
        {
            var row = rows.AddRow();
            WriteUpTo(ref row, column: 8);
            row.End();
        });
        Assert.Contains("'effects'", missing.Message);
        Assert.Equal(0, rows.Count);

        rows.Clear();
        var tooMany = Assert.Throws<InvalidOperationException>(() =>
        {
            var row = rows.AddRow();
            WriteUpTo(ref row, column: 9);
            row.Int64(1);
        });
        Assert.Contains("9 columns", tooMany.Message);
    }

    [Fact]
    public void NullCell_ReadAsAValue_Throws_EvenOverAnOldValue()
    {
        var rows = new RowBuffer(EveryType);
        FillRow(rows, 1);   // owner holds a guid in row 0
        rows.Clear();
        var row = rows.AddRow();
        WriteUpTo(ref row, column: 9);   // the same row 0, owner NULL
        row.End();

        Assert.Throws<InvalidOperationException>(() => rows.GetGuid(0, 7));
        var reader = Assert.Throws<InvalidOperationException>(() =>
        {
            var r = rows.ReadRow(0);
            r.Int64(); r.Boolean(); r.Int16(); r.Int32(); r.Float32(); r.Float64(); r.Text();
            r.Guid();
        });
        Assert.Contains("'owner'", reader.Message);
        Assert.Contains("NULL", reader.Message);
    }

    [Fact]
    public void ReadPastTheLastColumn_Throws()
    {
        var rows = new RowBuffer(EveryType);
        FillRow(rows, 1);

        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            var r = rows.ReadRow(0);
            r.Int64(); r.Boolean(); r.Int16(); r.Int32(); r.Float32(); r.Float64(); r.Text(); r.Guid(); r.Utf8();
            r.IsNull();
        });
        Assert.Contains("9 columns", error.Message);
    }

    [Fact]
    public void ReadRow_PastCount_Throws()
    {
        var rows = new RowBuffer(EveryType);
        FillRow(rows, 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => rows.ReadRow(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rows.GetInt64(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => rows.GetInt64(0, 9));
    }

    [Fact]
    public void Clear_KeepsTheCapacity()
    {
        var rows = new RowBuffer(EveryType);
        for (var i = 0; i < 1000; i++)
            FillRow(rows, i);
        rows.Clear();
        Assert.Equal(0, rows.Count);
        for (var i = 0; i < 1000; i++)
            FillRow(rows, i);
        rows.Clear();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
            FillRow(rows, i);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Equal(1000, rows.Count);
        Assert.Equal(999, rows.ReadRow(999).Int64());
    }

    private static void FillRow(RowBuffer rows, long id)
    {
        var row = rows.AddRow();
        row.Int64(id);
        row.Boolean(true);
        row.Int16(2);
        row.Int32(3);
        row.Float32(4.5f);
        row.Float64(5.5);
        row.Text("name"u8);
        row.Guid(Owner);
        row.Json("{}"u8);
        row.End();
    }

    // Writes columns [0, column) with valid values.
    private static void WriteUpTo(ref RowWriter row, int column)
    {
        if (column > 0) row.Int64(1);
        if (column > 1) row.Boolean(true);
        if (column > 2) row.Int16(2);
        if (column > 3) row.Int32(3);
        if (column > 4) row.Float32(4);
        if (column > 5) row.Float64(5);
        if (column > 6) row.Text("n"u8);
        if (column > 7) row.Null();
        if (column > 8) row.Json("{}"u8);
    }
}
