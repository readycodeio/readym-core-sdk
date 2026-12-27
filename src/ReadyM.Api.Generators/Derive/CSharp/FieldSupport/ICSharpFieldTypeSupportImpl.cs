using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.FieldSupport;

/// <summary>
/// How one kind of field behaves in a networked component: its getter, setter, dirty flag and delta. It never decides how the
/// value is written: it asks the context to serialize the value, which goes to the
/// <see cref="Serialization.ICSharpTypeSerializationImpl"/> for its type.
/// </summary>
internal interface ICSharpFieldTypeSupportImpl : IDeriveSupportImplBase<ITypeSymbol>
{
    void EmitDirtyMethods(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitAccessorMethods(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitNotifyChangesMethods(ITypeSymbol sourceType, CSharpEmitFieldSupportContext context);
    void EmitSerializeBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitDeserializeBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, bool resolveConflicts);
    void EmitWriteDeltaBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitReadDeltaBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, bool resolveConflicts);

    void EmitFieldEnum(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);

    bool HasDispose(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitDisposeBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);

    void EmitAssignComponentBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
}
