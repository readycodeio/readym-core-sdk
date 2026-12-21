using System.Text.Json;
using ReadyM.Api.Saves.Database;
using ReadyM.Api.Saves.Database.Schema;

namespace ReadyM.Api.Tests.Saves.Database.Schema;

public sealed class SchemaJsonTests
{
    private static readonly TableModel Health = new(
        "HealthComponent",
        [
            new ColumnModel("entity_id", SaveColumnType.Int64, false, null),
            new ColumnModel("max", SaveColumnType.Float32, false, "0"),
            new ColumnModel("note", SaveColumnType.Text, false, ""),
        ],
        ["entity_id"],
        [new IndexModel(["max", "note"], Unique: true)]);

    private const string HealthJson =
        """{"name":"HealthComponent","columns":[{"name":"entity_id","type":"Int64","nullable":false,"default":null},"""
        + """{"name":"max","type":"Float32","nullable":false,"default":"0"},{"name":"note","type":"Text","nullable":false,"default":""}]"""
        + ""","key":["entity_id"],"indexes":[{"columns":["max","note"],"unique":true}]}""";

    private const string MaxJson = """{"name":"max","type":"Float32","nullable":false,"default":"0"}""";

    [Fact]
    public void ExactText_IsPinned()
    {
        Assert.Equal("""{"tables":[""" + HealthJson + "]}", new SchemaModel([Health]).ToJson());
        Assert.Equal("""{"tables":[{"real_name":"c_health","table":""" + HealthJson + "}]}",
            new SchemaSnapshot([new SnapshotTable("c_health", Health)]).ToJson());
        Assert.Equal(
            "["
            + """{"op":"create_table","table":"Gold","columns":[""" + MaxJson + """],"key":["max"]},"""
            + """{"op":"add_column","table":"HealthComponent","column":""" + MaxJson + "},"
            + """{"op":"create_index","table":"HealthComponent","index":{"columns":["max"],"unique":false}}"""
            + "]",
            SaveOp.ToJson(
            [
                new CreateTableOp("Gold", [Health.Columns[1]], ["max"]),
                new AddColumnOp("HealthComponent", Health.Columns[1]),
                new CreateIndexOp("HealthComponent", new IndexModel(["max"], false)),
            ]));
    }

    [Fact]
    public void Model_RoundTrip_KeepsEveryField()
    {
        var json = new SchemaModel([Health]).ToJson();

        var read = SchemaModel.FromJson(json);

        var table = Assert.Single(read.Tables);
        Assert.Equal("HealthComponent", table.Name);
        Assert.Equal([Health.Columns[0], Health.Columns[1], Health.Columns[2]], table.Columns);
        Assert.Null(table.Columns[0].Default);
        Assert.Equal("", table.Columns[2].Default);
        Assert.Equal(["entity_id"], table.Key);
        var index = Assert.Single(table.Indexes);
        Assert.Equal(["max", "note"], index.Columns);
        Assert.True(index.Unique);
        Assert.Equal(json, read.ToJson());
    }

    [Fact]
    public void Snapshot_RoundTrip_KeepsEveryField()
    {
        var json = new SchemaSnapshot([new SnapshotTable("c_health", Health)]).ToJson();

        var read = SchemaSnapshot.FromJson(json);

        var table = Assert.Single(read.Tables);
        Assert.Equal("c_health", table.RealName);
        Assert.Equal("HealthComponent", table.Table.Name);
        Assert.Equal(json, read.ToJson());
        Assert.Equal("""{"tables":[]}""", SchemaSnapshot.Empty.ToJson());
        Assert.Empty(SchemaSnapshot.FromJson("""{"tables":[]}""").Tables);
    }

    [Fact]
    public void EveryOperation_RoundTrip_KeepsItsTypeAndFields()
    {
        var max = Health.Columns[1];
        var json = SaveOp.ToJson(
        [
            new CreateTableOp("Gold", [max], ["max"]),
            new AddColumnOp("HealthComponent", max),
            new CreateIndexOp("HealthComponent", new IndexModel(["max"], true)),
        ]);

        var read = SaveOp.ListFromJson(json);

        Assert.Equal(3, read.Count);
        var create = Assert.IsType<CreateTableOp>(read[0]);
        Assert.Equal("Gold", create.Table);
        Assert.Equal([max], create.Columns);
        Assert.Equal(["max"], create.Key);
        var add = Assert.IsType<AddColumnOp>(read[1]);
        Assert.Equal("HealthComponent", add.Table);
        Assert.Equal(max, add.Column);
        var index = Assert.IsType<CreateIndexOp>(read[2]);
        Assert.Equal("HealthComponent", index.Table);
        Assert.Equal(["max"], index.Index.Columns);
        Assert.True(index.Index.Unique);
        Assert.Equal(json, SaveOp.ToJson(read));
    }

    [Theory]
    [InlineData("""[{"op":"drop_table","table":"Gold"}]""")]
    [InlineData("""[{"table":"HealthComponent","column":{"name":"max","type":"Float32","nullable":false,"default":"0"}}]""")]
    public void OperationOutsideTheSet_Throws(string json)
    {
        Assert.Throws<JsonException>(() => SaveOp.ListFromJson(json));
    }

    [Theory]
    [InlineData("""{"tables":[{"name":"T","columns":[{"name":"c","type":"Int32","nullable":false,"default":null,"size":4}],"key":["c"],"indexes":[]}]}""")]
    [InlineData("""{"tables":[{"name":"T","columns":[{"name":"c","type":"Int32","default":null}],"key":["c"],"indexes":[]}]}""")]
    [InlineData("""{"tables":[{"name":"T","columns":[{"name":"c","type":"Int32","nullable":false}],"key":["c"],"indexes":[]}]}""")]
    [InlineData("""{"tables":[{"name":null,"columns":[],"key":[],"indexes":[]}]}""")]
    [InlineData("""{"tables":[{"name":"T","columns":[],"key":null,"indexes":[]}]}""")]
    [InlineData("""{"tables":[{"name":"T","columns":[{"name":"c","type":"Int128","nullable":false,"default":null}],"key":["c"],"indexes":[]}]}""")]
    [InlineData("""null""")]
    public void ModelThatIsNotOne_Throws(string json)
    {
        Assert.Throws<JsonException>(() => SchemaModel.FromJson(json));
    }

    [Fact]
    public void SnapshotThatIsNotOne_Throws()
    {
        Assert.Throws<JsonException>(() => SchemaSnapshot.FromJson("""{"tables":[{"table":{"name":"T","columns":[],"key":[],"indexes":[]}}]}"""));
        Assert.Throws<JsonException>(() => SchemaSnapshot.FromJson("null"));
        Assert.Throws<JsonException>(() => SaveOp.ListFromJson("null"));
    }
}
