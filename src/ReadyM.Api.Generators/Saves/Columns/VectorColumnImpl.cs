using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>A System.Numerics vector: one Float32 column per component, <c>_x</c> to <c>_w</c>.</summary>
internal sealed class VectorColumnImpl : ISaveColumnMappingImpl
{
    public bool Supports(ITypeSymbol type) => SerializationHelper.IsVectorLike(type);

    public SaveColumnMap Map(ITypeSymbol type, string saveKey) => SaveColumnMap.Of(Components(type)
        .Select(c => new SaveColumn(DatabaseNameHelper.Column(saveKey + "_" + c), "Float32", false))
        .ToArray());

    public void EmitWrite(SaveRowEmitContext context)
    {
        foreach (var component in Components(context.Type))
            context.AppendLine($"row.Float32({context.Field}.{component.ToUpperInvariant()});");
    }

    public void EmitRead(SaveRowEmitContext context)
    {
        var components = Components(context.Type).Select(_ => "row.Float32()");
        context.AppendLine($"{context.Field} = new {context.TypeName}({string.Join(", ", components)});");
    }

    private static string[] Components(ITypeSymbol type) => type.Name switch
    {
        "Vector2" => ["x", "y"],
        "Vector3" => ["x", "y", "z"],
        "Vector4" => ["x", "y", "z", "w"],
        _ => throw new ArgumentException($"'{type.ToDisplayString()}' is no System.Numerics vector.", nameof(type)),
    };
}
