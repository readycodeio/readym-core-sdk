using System.Text;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Tests.Saves.Database;

public sealed class RowJsonTests
{
    private static readonly ColumnDescriptor Key = new("entity_id", SaveColumnType.Int64, false);
    private static readonly ColumnDescriptor Items = new("items", SaveColumnType.Json, true);
    private static readonly ColumnDescriptor More = new("more", SaveColumnType.Json, true);
    private static readonly ColumnDescriptor Count = new("count", SaveColumnType.Int32, false);

    private static RowBuffer Rows(params ColumnDescriptor[] values) => new(new TableDescriptor("c_test", [Key], values));

    [Fact]
    public void Json_WrittenThenRead_IsTheSameJsonAndValues()
    {
        var rows = Rows(Items, Count);
        var row = rows.AddRow();
        row.Int64(1);
        var writer = row.BeginJson();
        writer.BeginArray(2);
        writer.BeginObject();
        writer.Name("Form");
        writer.Write(7u);
        writer.EndObject();
        writer.Write("x");
        writer.EndArray();
        row.EndJson();
        row.Int32(3);
        row.End();

        Assert.Equal("""[{"Form":7},"x"]""", Encoding.UTF8.GetString(rows.GetUtf8(0, 1)));

        var read = rows.ReadRow(0);
        Assert.Equal(1, read.Int64());
        var reader = read.BeginJson();
        reader.BeginArray();
        Assert.True(reader.HasMoreElements());
        reader.BeginObject();
        reader.Name("Form");
        Assert.Equal(7u, reader.ReadUInt());
        reader.EndObject();
        Assert.True(reader.HasMoreElements());
        Assert.Equal("x", reader.ReadString());
        Assert.False(reader.HasMoreElements());
        reader.EndArray();
        read.EndJson();
        Assert.Equal(3, read.Int32());
    }

    [Fact]
    public void Json_OfEveryRow_IsItsOwn()
    {
        var rows = Rows(Items);
        for (var i = 0; i < 3; i++)
        {
            var row = rows.AddRow();
            row.Int64(i);
            row.BeginJson().Write(i * 10);
            row.EndJson();
            row.End();
        }

        Assert.Equal(["0", "10", "20"], Enumerable.Range(0, 3).Select(i => Encoding.UTF8.GetString(rows.GetUtf8(i, 1))));
        for (var i = 2; i >= 0; i--)
        {
            var read = rows.ReadRow(i);
            read.Int64();
            Assert.Equal(i * 10, read.BeginJson().ReadInt());
            read.EndJson();
        }
    }

    [Fact]
    public void TwoJsonColumns_InOneRow_ReadBackInOrder()
    {
        var rows = Rows(Items, More);
        var row = rows.AddRow();
        row.Int64(1);
        row.BeginJson().Write("first");
        row.EndJson();
        row.BeginJson().Write("second");
        row.EndJson();
        row.End();

        var read = rows.ReadRow(0);
        read.Int64();
        var first = read.BeginJson().ReadString();
        read.EndJson();
        var second = read.BeginJson().ReadString();
        read.EndJson();
        Assert.Equal(("first", "second"), (first, second));
    }

    [Fact]
    public void Json_IntoAColumnThatIsNotJson_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => BeginJsonInto(Rows(Count)));
        Assert.Equal("Column 'count' of 'c_test' is Int32, not Json.", error.Message);
    }

    [Fact]
    public void AnotherColumn_WhileJsonIsOpen_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => WriteWhileJsonIsOpen(Rows(Items, Count)));
        Assert.Equal("Column 'items' of 'c_test' is open as JSON until EndJson.", error.Message);
    }

    [Fact]
    public void EndJson_WithoutBeginJson_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => EndJsonUnopened(Rows(Items)));
        Assert.Equal("No JSON column of 'c_test' is open.", error.Message);
    }

    [Fact]
    public void ReadingJson_OfANullColumn_Throws()
    {
        var rows = Rows(Items);
        var row = rows.AddRow();
        row.Int64(1);
        row.Null();
        row.End();

        var error = Assert.Throws<InvalidOperationException>(() => BeginJsonRead(rows));
        Assert.Equal("Column 'items' of 'c_test' is NULL in row 0.", error.Message);
    }

    [Fact]
    public void AnotherRead_WhileJsonIsOpen_Throws()
    {
        var rows = Rows(Items, Count);
        var row = rows.AddRow();
        row.Int64(1);
        row.BeginJson().Write(1);
        row.EndJson();
        row.Int32(2);
        row.End();

        var error = Assert.Throws<InvalidOperationException>(() => ReadWhileJsonIsOpen(rows));
        Assert.Equal("Column 'items' of 'c_test' is open as JSON until EndJson.", error.Message);
    }

    [Fact]
    public void EndJson_OfAnUnclosedOrEmptyValue_Throws()
    {
        var unclosed = Assert.Throws<InvalidOperationException>(() => EndJsonAfter(Rows(Items), w => w.BeginObject()));
        Assert.Equal("Column 'items' of 'c_test': the JSON value is not closed.", unclosed.Message);
        var empty = Assert.Throws<InvalidOperationException>(() => EndJsonAfter(Rows(Items), _ => { }));
        Assert.Equal("Column 'items' of 'c_test': no JSON value was written.", empty.Message);
    }

    private static void EndJsonAfter(RowBuffer rows, Action<ReadyM.Api.Saves.ISaveWriter> write)
    {
        var row = rows.AddRow();
        row.Int64(1);
        write(row.BeginJson());
        row.EndJson();
    }

    private static void BeginJsonInto(RowBuffer rows)
    {
        var row = rows.AddRow();
        row.Int64(1);
        row.BeginJson();
    }

    private static void WriteWhileJsonIsOpen(RowBuffer rows)
    {
        var row = rows.AddRow();
        row.Int64(1);
        row.BeginJson();
        row.Int32(3);
    }

    private static void EndJsonUnopened(RowBuffer rows)
    {
        var row = rows.AddRow();
        row.Int64(1);
        row.EndJson();
    }

    private static void BeginJsonRead(RowBuffer rows)
    {
        var read = rows.ReadRow(0);
        read.Int64();
        read.BeginJson();
    }

    private static void ReadWhileJsonIsOpen(RowBuffer rows)
    {
        var read = rows.ReadRow(0);
        read.Int64();
        read.BeginJson();
        read.Int32();
    }
}
