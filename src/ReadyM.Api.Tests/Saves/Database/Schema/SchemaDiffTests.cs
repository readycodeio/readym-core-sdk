using ReadyM.Api.Saves.Database;
using ReadyM.Api.Saves.Database.Schema;

namespace ReadyM.Api.Tests.Saves.Database.Schema;

public sealed class SchemaDiffTests
{
    private static readonly ColumnModel EntityId = new("entity_id", SaveColumnType.Int64, false, null);
    private static readonly ColumnModel Slot = new("slot", SaveColumnType.Int32, false, null);
    private static readonly ColumnModel Current = new("current", SaveColumnType.Float32, false, "0");
    private static readonly ColumnModel Max = new("max", SaveColumnType.Float32, false, "0");
    private static readonly ColumnModel LastHit = new("last_hit", SaveColumnType.Guid, true, null);

    private static readonly ColumnModel Id = new("id", SaveColumnType.Int64, false, null);
    private static readonly ColumnModel PersistentId = new("persistent_id", SaveColumnType.Guid, false, null);
    private static readonly ColumnModel Layer = new("layer", SaveColumnType.Int32, false, "0");
    private static readonly IndexModel UniquePersistentId = new(["persistent_id"], Unique: true);
    private static readonly IndexModel ByLayer = new(["layer"], Unique: false);

    private static string RealNameOf(string saveName) => "c_" + saveName.ToLowerInvariant().Replace('.', '_');

    private static TableModel Health(params ColumnModel[] values) => Table("HealthComponent", [EntityId], values);

    private static TableModel Entities(params IndexModel[] indexes) => new("entities", [Id, PersistentId, Layer], ["id"], indexes);

    private static TableModel Table(string name, ColumnModel[] key, ColumnModel[] values, params IndexModel[] indexes)
        => new(name, [..key, ..values], key.Select(c => c.Name).ToArray(), indexes);

    private static SchemaSnapshot Stored(params TableModel[] tables)
        => new(tables.Select(t => new SnapshotTable(RealNameOf(t.Name), t)).ToArray());

    private static SchemaModel Model(params TableModel[] tables) => new(tables);

    private static SchemaDiff Diff(SchemaSnapshot stored, SchemaModel model) => SchemaDiff.Of(stored, model, RealNameOf);

    private static void AssertOperations(SaveOp[] expected, SchemaDiff diff)
        => Assert.Equal(SaveOp.ToJson(expected), SaveOp.ToJson(diff.Operations));

    private static void AssertSnapshot(SchemaSnapshot expected, SchemaDiff diff)
        => Assert.Equal(expected.ToJson(), diff.Snapshot.ToJson());

    [Fact]
    public void EmptySnapshot_CreatesEveryTableThenItsIndexes_InModelOrder()
    {
        var entities = Entities(UniquePersistentId, ByLayer);
        var health = Health(Current, LastHit);

        var diff = Diff(SchemaSnapshot.Empty, Model(entities, health));

        AssertOperations(
        [
            new CreateTableOp("entities", [Id, PersistentId, Layer], ["id"]),
            new CreateIndexOp("entities", UniquePersistentId),
            new CreateIndexOp("entities", ByLayer),
            new CreateTableOp("HealthComponent", [EntityId, Current, LastHit], ["entity_id"]),
        ], diff);
        Assert.Empty(diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(new SchemaSnapshot(
        [
            new SnapshotTable("c_entities", entities),
            new SnapshotTable("c_healthcomponent", health),
        ]), diff);
    }

    [Fact]
    public void SameModel_ChangesNothing_AndKeepsTheSnapshot()
    {
        var stored = Stored(Entities(UniquePersistentId), Health(Current, LastHit));

        var diff = Diff(stored, Model(Entities(UniquePersistentId), Health(Current, LastHit)));

        Assert.Empty(diff.Operations);
        Assert.Empty(diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(stored, diff);
    }

    [Fact]
    public void SnapshotOfADiff_DiffedAgainstTheSameModel_HasNoOperationOrRefusal()
    {
        var stored = Stored(Entities(), Health(Current, LastHit));
        var model = Model(Entities(ByLayer), Health(Current, Max), Table("Gold", [EntityId], [Layer]));

        var first = Diff(stored, model);
        AssertOperations(
        [
            new CreateIndexOp("entities", ByLayer),
            new AddColumnOp("HealthComponent", Max),
            new CreateTableOp("Gold", [EntityId, Layer], ["entity_id"]),
        ], first);
        Assert.Empty(first.Refusals);

        var second = Diff(first.Snapshot, model);

        Assert.Empty(second.Operations);
        Assert.Empty(second.Refusals);
        Assert.Equal([new SchemaLeftover(SchemaLeftoverKind.Column, "HealthComponent", "last_hit")], second.Leftovers);
        AssertSnapshot(first.Snapshot, second);
    }

    [Fact]
    public void NewColumn_NullableOrWithADefault_IsAdded_AtTheEndOfTheSnapshot()
    {
        var stored = Stored(Health(Current));

        var diff = Diff(stored, Model(Health(Max, LastHit, Current)));

        AssertOperations(
        [
            new AddColumnOp("HealthComponent", Max),
            new AddColumnOp("HealthComponent", LastHit),
        ], diff);
        Assert.Empty(diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(Stored(Health(Current, Max, LastHit)), diff);
    }

    [Fact]
    public void NewColumn_NotNullWithoutDefault_IsRefused()
    {
        var noDefault = Max with { Default = null };

        var diff = Diff(Stored(Health(Current)), Model(Health(Current, noDefault)));

        Assert.Empty(diff.Operations);
        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.ColumnAddedWithoutDefault, "HealthComponent", "max", "absent", "Float32 NOT NULL")],
            diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(Stored(Health(Current)), diff);
    }

    [Fact]
    public void NewIndex_IsCreated_AtTheEndOfTheSnapshot()
    {
        var diff = Diff(Stored(Entities(UniquePersistentId)), Model(Entities(ByLayer, UniquePersistentId)));

        AssertOperations([new CreateIndexOp("entities", ByLayer)], diff);
        Assert.Empty(diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(Stored(Entities(UniquePersistentId, ByLayer)), diff);
    }

    [Fact]
    public void RemovedIndex_IsRefused()
    {
        var diff = Diff(Stored(Entities(UniquePersistentId)), Model(Entities()));

        Assert.Empty(diff.Operations);
        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.IndexRemoved, "entities", null, "unique (persistent_id)", "absent")],
            diff.Refusals);
        Assert.Empty(diff.Leftovers);
    }

    [Fact]
    public void IndexMadeUnique_IsRefusedAsRemoved()
    {
        var uniqueLayer = ByLayer with { Unique = true };

        var diff = Diff(Stored(Entities(ByLayer)), Model(Entities(uniqueLayer)));

        AssertOperations([new CreateIndexOp("entities", uniqueLayer)], diff);
        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.IndexRemoved, "entities", null, "index (layer)", "absent")],
            diff.Refusals);
    }

    [Fact]
    public void RemovedColumn_IsLeftInPlace_AndStaysInTheSnapshot()
    {
        var stored = Stored(Health(Current, Max));

        var diff = Diff(stored, Model(Health(Current)));

        Assert.Empty(diff.Operations);
        Assert.Empty(diff.Refusals);
        Assert.Equal([new SchemaLeftover(SchemaLeftoverKind.Column, "HealthComponent", "max")], diff.Leftovers);
        AssertSnapshot(stored, diff);
    }

    [Fact]
    public void RemovedTable_IsLeftInPlace_AndStaysInTheSnapshot()
    {
        var stored = Stored(Table("Gold", [EntityId], [Layer]), Health(Current));

        var diff = Diff(stored, Model(Health(Current)));

        Assert.Empty(diff.Operations);
        Assert.Empty(diff.Refusals);
        Assert.Equal([new SchemaLeftover(SchemaLeftoverKind.Table, "Gold", null)], diff.Leftovers);
        AssertSnapshot(stored, diff);
    }

    [Fact]
    public void ReaddedColumn_SameType_ChangesNothing()
    {
        var stored = Diff(Stored(Health(Current, Max)), Model(Health(Current))).Snapshot;

        var diff = Diff(stored, Model(Health(Current, Max)));

        Assert.Empty(diff.Operations);
        Assert.Empty(diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(Stored(Health(Current, Max)), diff);
    }

    [Fact]
    public void ReaddedColumn_OtherType_IsRefused()
    {
        var stored = Diff(Stored(Health(Current, Max)), Model(Health(Current))).Snapshot;

        var diff = Diff(stored, Model(Health(Current, Max with { Type = SaveColumnType.Int32 })));

        Assert.Empty(diff.Operations);
        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.ColumnTypeChanged, "HealthComponent", "max", "Float32", "Int32")],
            diff.Refusals);
    }

    [Fact]
    public void ColumnNullabilityChanged_IsRefused()
    {
        var diff = Diff(Stored(Health(Current)), Model(Health(Current with { Nullable = true })));

        Assert.Empty(diff.Operations);
        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.ColumnNullabilityChanged, "HealthComponent", "current", "NOT NULL", "NULL")],
            diff.Refusals);
    }

    [Fact]
    public void ColumnDefaultChangedOrRemoved_IsRefused()
    {
        var diff = Diff(Stored(Health(Current, Max)), Model(Health(Current with { Default = "1" }, Max with { Default = null })));

        Assert.Empty(diff.Operations);
        Assert.Equal(
        [
            new SchemaRefusal(SchemaRefusalKind.ColumnDefaultChanged, "HealthComponent", "current", "'0'", "'1'"),
            new SchemaRefusal(SchemaRefusalKind.ColumnDefaultChanged, "HealthComponent", "max", "'0'", "none"),
        ], diff.Refusals);
    }

    [Fact]
    public void EveryDifferenceOfOneColumn_IsRefused()
    {
        var diff = Diff(Stored(Health(Current)), Model(Health(new ColumnModel("current", SaveColumnType.Int32, true, null))));

        Assert.Equal(
        [
            new SchemaRefusal(SchemaRefusalKind.ColumnTypeChanged, "HealthComponent", "current", "Float32", "Int32"),
            new SchemaRefusal(SchemaRefusalKind.ColumnNullabilityChanged, "HealthComponent", "current", "NOT NULL", "NULL"),
            new SchemaRefusal(SchemaRefusalKind.ColumnDefaultChanged, "HealthComponent", "current", "'0'", "none"),
        ], diff.Refusals);
    }

    [Fact]
    public void KeyChanged_IsRefused_WithTheNewKeyColumn()
    {
        var diff = Diff(Stored(Health(Current)), Model(Table("HealthComponent", [EntityId, Slot], [Current])));

        Assert.Empty(diff.Operations);
        Assert.Equal(
        [
            new SchemaRefusal(SchemaRefusalKind.KeyChanged, "HealthComponent", null, "entity_id", "entity_id, slot"),
            new SchemaRefusal(SchemaRefusalKind.ColumnAddedWithoutDefault, "HealthComponent", "slot", "absent", "Int32 NOT NULL"),
        ], diff.Refusals);
    }

    [Fact]
    public void KeyOrderChanged_IsRefused()
    {
        var stored = Stored(Table("Slots", [EntityId, Slot], [Current]));

        var diff = Diff(stored, Model(Table("Slots", [Slot, EntityId], [Current])));

        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.KeyChanged, "Slots", null, "entity_id, slot", "slot, entity_id")],
            diff.Refusals);
    }

    [Fact]
    public void RealNameChanged_IsRefused()
    {
        var diff = SchemaDiff.Of(Stored(Health(Current)), Model(Health(Current)), _ => "c_health_v2");

        Assert.Empty(diff.Operations);
        Assert.Equal(
            [new SchemaRefusal(SchemaRefusalKind.RealNameChanged, "HealthComponent", null, "c_healthcomponent", "c_health_v2")],
            diff.Refusals);
    }

    [Fact]
    public void ReorderedColumnsAndIndexes_ChangeNothing()
    {
        var stored = Stored(new TableModel("entities", [Id, PersistentId, Layer], ["id"], [UniquePersistentId, ByLayer]));

        var diff = Diff(stored, Model(new TableModel("entities", [Layer, PersistentId, Id], ["id"], [ByLayer, UniquePersistentId])));

        Assert.Empty(diff.Operations);
        Assert.Empty(diff.Refusals);
        Assert.Empty(diff.Leftovers);
        AssertSnapshot(stored, diff);
    }

    [Fact]
    public void TwoModelTablesOnOneRealName_Throws()
    {
        var error = Assert.Throws<ArgumentException>(
            () => Diff(SchemaSnapshot.Empty, Model(Table("bank.accounts", [EntityId], []), Table("bank_accounts", [EntityId], []))));

        Assert.Equal("Tables 'bank.accounts' and 'bank_accounts' have the same real name 'c_bank_accounts'.", error.Message);
    }

    [Fact]
    public void NewTableOnTheRealNameOfAStoredOne_Throws()
    {
        var stored = Stored(Table("bank.accounts", [EntityId], []));

        var error = Assert.Throws<ArgumentException>(() => Diff(stored, Model(Table("bank_accounts", [EntityId], []))));

        Assert.Equal("Tables 'bank.accounts' and 'bank_accounts' have the same real name 'c_bank_accounts'.", error.Message);
    }

    [Fact]
    public void RealNameBreakingTheNamingRule_Throws()
    {
        var error = Assert.Throws<ArgumentException>(
            () => SchemaDiff.Of(SchemaSnapshot.Empty, Model(Health(Current)), _ => "c-health"));

        Assert.Equal("Table 'HealthComponent', real name 'c-health' has '-'; names are [a-z0-9_] only.", error.Message);
    }

    [Fact]
    public void BrokenModelOrSnapshot_Throws_BeforeAnyComparison()
    {
        var brokenModel = Model(Table("HealthComponent", [EntityId], [Current, Current]));
        var brokenSnapshot = new SchemaSnapshot([new SnapshotTable("C_Health", Health(Current))]);

        var model = Assert.Throws<ArgumentException>(() => Diff(SchemaSnapshot.Empty, brokenModel));
        var snapshot = Assert.Throws<ArgumentException>(() => Diff(brokenSnapshot, Model(Health(Current))));

        Assert.Equal("Table 'HealthComponent', column 'current' is declared twice.", model.Message);
        Assert.Equal("Table 'HealthComponent', real name 'C_Health' has 'C'; names are [a-z0-9_] only.", snapshot.Message);
    }
}
