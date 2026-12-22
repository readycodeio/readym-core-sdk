namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>A field's columns, or why it has none.</summary>
internal readonly struct SaveColumnMap
{
    private SaveColumnMap(SaveColumn[] columns, string? refusal)
    {
        Columns = columns;
        Refusal = refusal;
    }

    /// <summary>The field's columns, in order; empty when refused.</summary>
    public SaveColumn[] Columns { get; }

    /// <summary>Why no column stores the field, as the end of a DSC002 message; null when it has columns.</summary>
    public string? Refusal { get; }

    public static SaveColumnMap Of(params SaveColumn[] columns) => new(columns, null);

    public static SaveColumnMap Refused(string reason) => new([], reason);
}
