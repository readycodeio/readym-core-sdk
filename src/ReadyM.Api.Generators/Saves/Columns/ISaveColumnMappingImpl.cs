using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>One way a field's type is stored in its component's table: its columns, and the row code that fills and reads them.</summary>
internal interface ISaveColumnMappingImpl : IDeriveSupportImplBase<ITypeSymbol>
{
    /// <summary>The columns of a field of <paramref name="type"/> saved under <paramref name="saveKey"/>, or why none fits.</summary>
    SaveColumnMap Map(ITypeSymbol type, string saveKey);

    /// <summary>The field's statements in <c>WriteRow</c>, one row value per column, in column order.</summary>
    void EmitWrite(SaveRowEmitContext context);

    /// <summary>The field's statements in <c>ReadRow</c>, reading what <see cref="EmitWrite"/> wrote.</summary>
    void EmitRead(SaveRowEmitContext context);
}
