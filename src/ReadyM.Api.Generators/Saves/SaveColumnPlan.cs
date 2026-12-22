using ReadyM.Api.Generators.Saves.Columns;

namespace ReadyM.Api.Generators.Saves;

/// <summary>How one saved field is stored: its columns, and the mapping that emits its row code.</summary>
internal sealed class SaveColumnPlan(DeriveMemberModel field, ISaveColumnMappingImpl mapping, SaveColumn[] columns)
{
    public DeriveMemberModel Field { get; } = field;
    public ISaveColumnMappingImpl Mapping { get; } = mapping;
    public SaveColumn[] Columns { get; } = columns;
}

/// <summary>One column of a plan.</summary>
internal readonly struct SaveColumn(string name, string type, bool nullable)
{
    public readonly string Name = name;
    public readonly string Type = type;
    public readonly bool Nullable = nullable;
}
