using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>
/// What changes between an owner's stored snapshot and its model: the additive operations, the differences they cannot
/// make, and what is left in place.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SchemaDiff
{
    private SchemaDiff(
        IReadOnlyList<SaveOp> operations, IReadOnlyList<SchemaRefusal> refusals, IReadOnlyList<SchemaLeftover> leftovers,
        SchemaSnapshot snapshot)
    {
        Operations = operations;
        Refusals = refusals;
        Leftovers = leftovers;
        Snapshot = snapshot;
    }

    /// <summary>The additive operations, in the model's order: tables, then their columns, then their indexes.</summary>
    public IReadOnlyList<SaveOp> Operations { get; }

    /// <summary>The differences no additive operation makes; any of them refuses the start.</summary>
    public IReadOnlyList<SchemaRefusal> Refusals { get; }

    /// <summary>Tables and columns gone from the model, which stay in the database and in the snapshot.</summary>
    public IReadOnlyList<SchemaLeftover> Leftovers { get; }

    /// <summary>The stored snapshot with <see cref="Operations"/> applied: the database once they ran.</summary>
    public SchemaSnapshot Snapshot { get; }

    /// <summary>
    /// Compares <paramref name="model"/> with <paramref name="stored"/>; <paramref name="realNameOf"/> gives the real name
    /// of a table from its save name. Throws <see cref="ArgumentException"/> when either breaks a rule of the schema.
    /// </summary>
    public static SchemaDiff Of(SchemaSnapshot stored, SchemaModel model, Func<string, string> realNameOf)
    {
        SchemaRules.Check(model);
        SchemaRules.Check(stored);

        var storedByName = stored.Tables.ToDictionary(t => t.Table.Name, StringComparer.Ordinal);
        var storedOwners = stored.Tables.ToDictionary(t => t.RealName, t => t.Table.Name, StringComparer.Ordinal);
        var modelOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        var realNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in model.Tables)
        {
            var realName = realNameOf(table.Name);
            realNames.Add(table.Name, realName);
            SchemaRules.CheckRealName(table.Name, realName);
            SchemaRules.CheckRealNameIsFree(modelOwners, table.Name, realName);
            if (!storedByName.ContainsKey(table.Name))
                SchemaRules.CheckRealNameIsFree(storedOwners, table.Name, realName);
        }

        var diff = new Builder();
        var snapshot = stored.Tables.ToList();
        foreach (var table in model.Tables)
        {
            var realName = realNames[table.Name];
            if (storedByName.TryGetValue(table.Name, out var existing))
            {
                snapshot[snapshot.IndexOf(existing)] = Compare(existing, table, realName, diff);
                continue;
            }

            diff.Operations.Add(new CreateTableOp(table.Name, table.Columns, table.Key));
            foreach (var index in table.Indexes)
                diff.Operations.Add(new CreateIndexOp(table.Name, index));
            snapshot.Add(new SnapshotTable(realName, table));
        }

        var modelNames = new HashSet<string>(model.Tables.Select(t => t.Name), StringComparer.Ordinal);
        foreach (var table in stored.Tables.Where(t => !modelNames.Contains(t.Table.Name)))
            diff.Leftovers.Add(new SchemaLeftover(SchemaLeftoverKind.Table, table.Table.Name, null));

        return new SchemaDiff(diff.Operations, diff.Refusals, diff.Leftovers, new SchemaSnapshot(snapshot));
    }

    /// <summary>One stored table against its model; returns it as the database holds it once the operations ran.</summary>
    private static SnapshotTable Compare(SnapshotTable stored, TableModel table, string realName, Builder diff)
    {
        var was = stored.Table;
        if (stored.RealName != realName)
            diff.Refuse(SchemaRefusalKind.RealNameChanged, table.Name, null, stored.RealName, realName);
        if (!was.Key.SequenceEqual(table.Key, StringComparer.Ordinal))
            diff.Refuse(SchemaRefusalKind.KeyChanged, table.Name, null, string.Join(", ", was.Key), string.Join(", ", table.Key));

        var columns = was.Columns.ToList();
        foreach (var column in table.Columns)
        {
            var old = was.Columns.FirstOrDefault(c => c.Name == column.Name);
            if (old is null)
            {
                if (column.Nullable || column.Default is not null)
                {
                    diff.Operations.Add(new AddColumnOp(table.Name, column));
                    columns.Add(column);
                }
                else
                {
                    diff.Refuse(SchemaRefusalKind.ColumnAddedWithoutDefault, table.Name, column.Name, "absent",
                        $"{column.Type} {NullText(column)}");
                }
                continue;
            }

            if (old.Type != column.Type)
                diff.Refuse(SchemaRefusalKind.ColumnTypeChanged, table.Name, column.Name, old.Type.ToString(), column.Type.ToString());
            if (old.Nullable != column.Nullable)
                diff.Refuse(SchemaRefusalKind.ColumnNullabilityChanged, table.Name, column.Name, NullText(old), NullText(column));
            if (old.Default != column.Default)
                diff.Refuse(SchemaRefusalKind.ColumnDefaultChanged, table.Name, column.Name, DefaultText(old), DefaultText(column));
        }
        foreach (var old in was.Columns.Where(o => table.Columns.All(c => c.Name != o.Name)))
            diff.Leftovers.Add(new SchemaLeftover(SchemaLeftoverKind.Column, table.Name, old.Name));

        var indexes = was.Indexes.ToList();
        foreach (var index in table.Indexes.Where(i => !was.Indexes.Any(o => Same(o, i))))
        {
            diff.Operations.Add(new CreateIndexOp(table.Name, index));
            indexes.Add(index);
        }
        foreach (var old in was.Indexes.Where(o => !table.Indexes.Any(i => Same(o, i))))
            diff.Refuse(SchemaRefusalKind.IndexRemoved, table.Name, null, IndexText(old), "absent");

        return new SnapshotTable(stored.RealName, new TableModel(was.Name, columns, was.Key, indexes));
    }

    private static bool Same(IndexModel a, IndexModel b) => a.Unique == b.Unique && a.Columns.SequenceEqual(b.Columns, StringComparer.Ordinal);

    private static string NullText(ColumnModel column) => column.Nullable ? "NULL" : "NOT NULL";

    private static string DefaultText(ColumnModel column) => column.Default is { } text ? $"'{text}'" : "none";

    private static string IndexText(IndexModel index) => $"{(index.Unique ? "unique" : "index")} ({string.Join(", ", index.Columns)})";

    /// <summary>Collects a diff's operations, refusals and leftovers while the tables are compared.</summary>
    private sealed class Builder
    {
        public readonly List<SaveOp> Operations = [];
        public readonly List<SchemaRefusal> Refusals = [];
        public readonly List<SchemaLeftover> Leftovers = [];

        public void Refuse(SchemaRefusalKind kind, string table, string? column, string was, string now)
            => Refusals.Add(new SchemaRefusal(kind, table, column, was, now));
    }
}

/// <summary>One difference the schema sync cannot make, with what it was and what the model now has.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct SchemaRefusal(SchemaRefusalKind Kind, string Table, string? Column, string Was, string Now);

/// <summary>What a <see cref="SchemaRefusal"/> is about.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public enum SchemaRefusalKind
{
    /// <summary>The save name resolves to another real name than the stored one.</summary>
    RealNameChanged = 1,

    /// <summary>The key columns differ, or their order.</summary>
    KeyChanged = 2,

    /// <summary>A column's type differs.</summary>
    ColumnTypeChanged = 3,

    /// <summary>A column's nullability differs.</summary>
    ColumnNullabilityChanged = 4,

    /// <summary>A column's default differs.</summary>
    ColumnDefaultChanged = 5,

    /// <summary>A new column takes no NULL and has no default, so existing rows have no value for it.</summary>
    ColumnAddedWithoutDefault = 6,

    /// <summary>An index is gone from the model.</summary>
    IndexRemoved = 7,
}

/// <summary>A table or a column gone from the model, left in the database.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct SchemaLeftover(SchemaLeftoverKind Kind, string Table, string? Column);

/// <summary>What a <see cref="SchemaLeftover"/> is.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public enum SchemaLeftoverKind
{
    /// <summary>A whole table.</summary>
    Table = 1,

    /// <summary>One column of a table the model still has.</summary>
    Column = 2,
}
