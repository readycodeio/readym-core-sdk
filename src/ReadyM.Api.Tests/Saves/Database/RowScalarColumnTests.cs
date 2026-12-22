using ReadyM.Api.Saves;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Tests.Saves.Database;

public sealed class RowScalarColumnTests
{
    private static readonly ColumnDescriptor Key = new("entity_id", SaveColumnType.Int64, false);

    private static RowBuffer Rows(SaveColumnType type) => new(new TableDescriptor("c_test", [Key], [new ColumnDescriptor("value", type, false)]));

    [Fact]
    public void EveryScalar_IntoItsColumn_ReadsBack()
    {
        Assert.True(RoundTrip(SaveColumnType.Boolean, w => w.Write(true), r => r.ReadBool()));
        Assert.Equal((byte)255, RoundTrip(SaveColumnType.Int16, w => w.Write((byte)255), r => r.ReadByte()));
        Assert.Equal((sbyte)-128, RoundTrip(SaveColumnType.Int16, w => w.Write((sbyte)-128), r => r.ReadSByte()));
        Assert.Equal(short.MinValue, RoundTrip(SaveColumnType.Int16, w => w.Write(short.MinValue), r => r.ReadShort()));
        Assert.Equal(ushort.MaxValue, RoundTrip(SaveColumnType.Int32, w => w.Write(ushort.MaxValue), r => r.ReadUShort()));
        Assert.Equal(int.MinValue, RoundTrip(SaveColumnType.Int32, w => w.Write(int.MinValue), r => r.ReadInt()));
        Assert.Equal(uint.MaxValue, RoundTrip(SaveColumnType.Int64, w => w.Write(uint.MaxValue), r => r.ReadUInt()));
        Assert.Equal(long.MinValue, RoundTrip(SaveColumnType.Int64, w => w.Write(long.MinValue), r => r.ReadLong()));
        Assert.Equal((ulong)long.MaxValue, RoundTrip(SaveColumnType.Int64, w => w.Write((ulong)long.MaxValue), r => r.ReadULong()));
        Assert.Equal(1.5f, RoundTrip(SaveColumnType.Float32, w => w.Write(1.5f), r => r.ReadFloat()));
        Assert.Equal(-2.25, RoundTrip(SaveColumnType.Float64, w => w.Write(-2.25), r => r.ReadDouble()));
        Assert.Equal("ą b", RoundTrip(SaveColumnType.Text, w => w.Write("ą b"), r => r.ReadString()));
    }

    [Fact]
    public void Uint_IsStoredAsItsInt64Value()
    {
        var rows = Rows(SaveColumnType.Int64);
        Write(rows, w => w.Write(uint.MaxValue));

        Assert.Equal(4294967295L, rows.GetInt64(0, 1));
    }

    [Theory]
    [InlineData(SaveColumnType.Int16, 40000L, "Column 'value' of 'c_test' is Int16; 40000 does not fit.")]
    [InlineData(SaveColumnType.Int32, 3000000000L, "Column 'value' of 'c_test' is Int32; 3000000000 does not fit.")]
    public void IntegerThatDoesNotFit_Throws(SaveColumnType type, long value, string message)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Write(Rows(type), w => w.Write(value)));
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void UlongPastInt64_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Write(Rows(SaveColumnType.Int64), w => w.Write(ulong.MaxValue)));
        Assert.Equal("Column 'value' of 'c_test' is Int64; 18446744073709551615 does not fit.", error.Message);
    }

    [Theory]
    [InlineData(SaveColumnType.Int64)]
    [InlineData(SaveColumnType.Float64)]
    [InlineData(SaveColumnType.Text)]
    public void ValueOfAnotherKind_Throws(SaveColumnType type)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Write(Rows(type), w => w.Write(true)));
        Assert.Equal($"Column 'value' of 'c_test' is {type}, not Boolean.", error.Message);
    }

    [Theory]
    [InlineData(SaveColumnType.Guid)]
    [InlineData(SaveColumnType.Json)]
    public void ColumnWithoutScalars_Throws(SaveColumnType type)
    {
        var rows = new RowBuffer(new TableDescriptor("c_test", [Key], [new ColumnDescriptor("value", type, true)]));
        var error = Assert.Throws<InvalidOperationException>(() => Write(rows, w => w.Write(1)));
        Assert.Equal($"Column 'value' of 'c_test' is {type}, which holds no scalar.", error.Message);
    }

    [Fact]
    public void SecondValue_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Write(Rows(SaveColumnType.Int32), w => { w.Write(1); w.Write(2); }));
        Assert.Equal("Column 'value' of 'c_test' takes exactly one scalar; a second one was written.", error.Message);
    }

    [Fact]
    public void Structure_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Write(Rows(SaveColumnType.Int32), w => w.BeginObject()));
        Assert.Equal("Column 'value' of 'c_test' takes exactly one scalar, not an object.", error.Message);
        var name = Assert.Throws<InvalidOperationException>(() => Write(Rows(SaveColumnType.Int32), w => w.Name("x")));
        Assert.Equal("Column 'value' of 'c_test' takes exactly one scalar, not a name.", name.Message);
    }

    [Fact]
    public void NoValue_Throws_AtEnd()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Write(Rows(SaveColumnType.Int32), _ => { }));
        Assert.Equal("Column 'value' of 'c_test' takes exactly one scalar; none was written.", error.Message);
    }

    [Fact]
    public void AnotherColumn_WhileScalarColumnIsOpen_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => WriteWhileOpen(Rows(SaveColumnType.Int32)));
        Assert.Equal("Column 'value' of 'c_test' is open as a scalar column until EndScalarColumn.", error.Message);
    }

    [Fact]
    public void ReadNarrowing_ThatDoesNotFit_Throws()
    {
        var rows = Rows(SaveColumnType.Int64);
        Write(rows, w => w.Write(-1L));

        var error = Assert.Throws<InvalidOperationException>(() => Read(rows, r => r.ReadUInt()));
        Assert.Equal("Column 'value' of 'c_test' holds -1, which does not fit a UInt32.", error.Message);
    }

    [Fact]
    public void Read_SecondValueOrNone_Throws()
    {
        var twice = Assert.Throws<InvalidOperationException>(() => Read(RowsHolding(5), r => r.ReadInt() + r.ReadInt()));
        Assert.Equal("Column 'value' of 'c_test' holds exactly one scalar; it was read already.", twice.Message);
        var none = Assert.Throws<InvalidOperationException>(() => Read(RowsHolding(5), _ => 0));
        Assert.Equal("Column 'value' of 'c_test' holds exactly one scalar; it was not read.", none.Message);
        var structure = Assert.Throws<InvalidOperationException>(() => Read(RowsHolding(5), r => { r.BeginObject(); return 0; }));
        Assert.Equal("Column 'value' of 'c_test' holds exactly one scalar, not an object.", structure.Message);
    }

    private static RowBuffer RowsHolding(int value)
    {
        var rows = Rows(SaveColumnType.Int32);
        Write(rows, w => w.Write(value));
        return rows;
    }

    [Fact]
    public void TryBeginObject_IsFalse_AndTheScalarStillReads()
    {
        var rows = Rows(SaveColumnType.Int64);
        Write(rows, w => w.Write(42u));

        Assert.Equal((false, 42u), Read(rows, r => (r.TryBeginObject(), r.ReadUInt())));
    }

    private static T RoundTrip<T>(SaveColumnType type, Action<ISaveWriter> write, Func<ISaveReader, T> read)
    {
        var rows = Rows(type);
        Write(rows, write);
        return Read(rows, read);
    }

    private static void Write(RowBuffer rows, Action<ISaveWriter> write)
    {
        var row = rows.AddRow();
        row.Int64(1);
        write(row.ScalarColumn());
        row.EndScalarColumn();
        row.End();
    }

    private static void WriteWhileOpen(RowBuffer rows)
    {
        var row = rows.AddRow();
        row.Int64(1);
        row.ScalarColumn();
        row.Int32(1);
    }

    private static T Read<T>(RowBuffer rows, Func<ISaveReader, T> read)
    {
        var row = rows.ReadRow(0);
        row.Int64();
        var value = read(row.ScalarColumn());
        row.EndScalarColumn();
        return value;
    }
}
