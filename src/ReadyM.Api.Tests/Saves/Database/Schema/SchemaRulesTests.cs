using ReadyM.Api.Saves.Database;
using ReadyM.Api.Saves.Database.Schema;

namespace ReadyM.Api.Tests.Saves.Database.Schema;

public sealed class SchemaRulesTests
{
    private static readonly ColumnModel EntityId = new("entity_id", SaveColumnType.Int64, false, null);
    private static readonly ColumnModel Current = new("current", SaveColumnType.Float32, false, "0");

    private static TableModel Health(ColumnModel[]? columns = null, string[]? key = null, IndexModel[]? indexes = null)
        => new("HealthComponent", columns ?? [EntityId, Current], key ?? ["entity_id"], indexes ?? []);

    public static TheoryData<TableModel[], string> BrokenModels() => new()
    {
        { [Health() with { Name = "" }], "A table has an empty save name." },
        { [Health(), Health()], "Table 'HealthComponent' is declared twice." },
        { [Health([EntityId, Current with { Name = "Current" }])], "Table 'HealthComponent', column name 'Current' has 'C'; names are [a-z0-9_] only." },
        { [Health([EntityId, Current with { Name = new string('c', 64) }])], $"Table 'HealthComponent', column name '{new string('c', 64)}' has 64 characters; the limit is 63." },
        { [Health([EntityId, Current, Current])], "Table 'HealthComponent', column 'current' is declared twice." },
        { [Health([EntityId, Current with { Type = 0 }])], "Table 'HealthComponent', column 'current' has an undefined type 0." },
        { [Health(key: [])], "Table 'HealthComponent' has no key column." },
        { [Health(key: ["slot"])], "Table 'HealthComponent' has key column 'slot', which is not one of its columns." },
        { [Health(key: ["entity_id", "entity_id"])], "Table 'HealthComponent' names key column 'entity_id' twice." },
        { [Health([EntityId with { Nullable = true }, Current])], "Table 'HealthComponent', key column 'entity_id' is nullable." },
        { [Health(indexes: [new IndexModel([], false)])], "Table 'HealthComponent' has an index with no column." },
        { [Health(indexes: [new IndexModel(["max"], false)])], "Table 'HealthComponent' has an index over 'max', which is not one of its columns." },
        { [Health(indexes: [new IndexModel(["current", "current"], false)])], "Table 'HealthComponent' has an index naming 'current' twice." },
        { [Health(indexes: [new IndexModel(["current"], false), new IndexModel(["current"], true)])], "Table 'HealthComponent' has two indexes over (current)." },
    };

    [Theory]
    [MemberData(nameof(BrokenModels))]
    public void BrokenModel_Throws_NamingTheRule(TableModel[] tables, string message)
    {
        var error = Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaModel(tables)));

        Assert.Equal(message, error.Message);
    }

    [Theory]
    [InlineData(SaveColumnType.Boolean, "True", "true")]
    [InlineData(SaveColumnType.Int32, "+1", "1")]
    [InlineData(SaveColumnType.Int32, "01", "1")]
    [InlineData(SaveColumnType.Float32, "1.50", "1.5")]
    [InlineData(SaveColumnType.Float64, "1e3", "1000")]
    [InlineData(SaveColumnType.Float64, " 1", "1")]
    [InlineData(SaveColumnType.Guid, "00000000-0000-0000-0000-00000000000A", "00000000-0000-0000-0000-00000000000a")]
    [InlineData(SaveColumnType.Guid, "{00000000-0000-0000-0000-000000000000}", "00000000-0000-0000-0000-000000000000")]
    [InlineData(SaveColumnType.Json, "[ ]", "[]")]
    public void DefaultThatIsNotCanonical_Throws_NamingTheCanonicalText(SaveColumnType type, string text, string canonical)
    {
        var table = Health([EntityId, new ColumnModel("value", type, false, text)]);

        var error = Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaModel([table])));

        Assert.Equal($"Table 'HealthComponent', column 'value' has default '{text}', which is not canonical; write '{canonical}'.", error.Message);
    }

    [Theory]
    [InlineData(SaveColumnType.Boolean, "1")]
    [InlineData(SaveColumnType.Int16, "40000")]
    [InlineData(SaveColumnType.Int32, "1.0")]
    [InlineData(SaveColumnType.Int64, " 1")]
    [InlineData(SaveColumnType.Float32, "abc")]
    [InlineData(SaveColumnType.Guid, "0")]
    [InlineData(SaveColumnType.Json, "{\"a\":")]
    public void DefaultThatDoesNotRead_Throws(SaveColumnType type, string text)
    {
        var table = Health([EntityId, new ColumnModel("value", type, false, text)]);

        var error = Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaModel([table])));

        Assert.Equal($"Table 'HealthComponent', column 'value' has default '{text}', which does not read as {type}.", error.Message);
    }

    [Theory]
    [InlineData(SaveColumnType.Float32)]
    [InlineData(SaveColumnType.Float64)]
    public void NaNDefault_Throws(SaveColumnType type)
    {
        var table = Health([EntityId, new ColumnModel("value", type, false, "NaN")]);

        var error = Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaModel([table])));

        Assert.Equal("Table 'HealthComponent', column 'value' has default 'NaN'; NaN is refused.", error.Message);
    }

    [Fact]
    public void EverySaveColumnType_TakesItsCanonicalDefaults()
    {
        var canonical = new Dictionary<SaveColumnType, string[]>
        {
            [SaveColumnType.Boolean] = ["false", "true"],
            [SaveColumnType.Int16] = ["0", "-32768", "32767"],
            [SaveColumnType.Int32] = ["0", "-1", "2147483647"],
            [SaveColumnType.Int64] = ["0", "-9223372036854775808"],
            [SaveColumnType.Float32] = ["0", "1.5", "-0", "Infinity", "3.4028235E+38"],
            [SaveColumnType.Float64] = ["0", "0.1", "-Infinity", "1E-300"],
            [SaveColumnType.Text] = ["", " a b ", "0"],
            [SaveColumnType.Guid] = ["00000000-0000-0000-0000-000000000000", "0123abcd-0000-0000-0000-00000000000a"],
            [SaveColumnType.Json] = ["[]", "{}", "{\"a\":[1,2]}"],
        };

        foreach (var type in Enum.GetValues<SaveColumnType>())
        {
            Assert.True(canonical.ContainsKey(type), $"No canonical defaults listed for {type}.");
            foreach (var text in canonical[type])
                SchemaRules.Check(new SchemaModel([Health([EntityId, new ColumnModel("value", type, false, text)])]));
        }
    }

    [Fact]
    public void ValidModel_Passes()
    {
        var gold = new TableModel(
            "bank.accounts",
            [EntityId, new ColumnModel("slot", SaveColumnType.Int32, false, null), new ColumnModel("owner", SaveColumnType.Guid, true, null)],
            ["entity_id", "slot"],
            [new IndexModel(["owner"], true), new IndexModel(["slot", "owner"], false)]);

        SchemaRules.Check(new SchemaModel([Health(), gold]));
        SchemaRules.Check(new SchemaModel([]));
    }

    [Fact]
    public void Snapshot_ChecksItsTablesAndRealNames()
    {
        var health = Health();
        var gold = health with { Name = "Gold" };

        Assert.Equal(
            "Table 'HealthComponent', column 'current' is declared twice.",
            Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaSnapshot(
                [new SnapshotTable("c_health", Health([EntityId, Current, Current]))]))).Message);
        Assert.Equal(
            "Table 'HealthComponent', real name '' is empty.",
            Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaSnapshot([new SnapshotTable("", health)]))).Message);
        Assert.Equal(
            "Table 'HealthComponent' is declared twice.",
            Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaSnapshot(
                [new SnapshotTable("c_a", health), new SnapshotTable("c_b", health)]))).Message);
        Assert.Equal(
            "Tables 'HealthComponent' and 'Gold' have the same real name 'c_health'.",
            Assert.Throws<ArgumentException>(() => SchemaRules.Check(new SchemaSnapshot(
                [new SnapshotTable("c_health", health), new SnapshotTable("c_health", gold)]))).Message);

        SchemaRules.Check(new SchemaSnapshot([new SnapshotTable("c_health", health), new SnapshotTable("c_gold", gold)]));
    }
}
