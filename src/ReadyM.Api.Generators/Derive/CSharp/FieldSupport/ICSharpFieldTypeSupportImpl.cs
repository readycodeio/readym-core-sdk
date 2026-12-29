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
    void EmitWriteDeltaBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);

    /// <summary>Declares what the field is read into, and answers its name.</summary>
    string EmitDeserializeTarget(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitDeserializeBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, string target);
    void EmitReadDeltaBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, string target);

    /// <summary>Puts what was read into the field, once the whole component was.</summary>
    void EmitAssignReadBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, string target, bool resolveConflicts);
    void EmitAssignReadDeltaBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, string target, bool resolveConflicts);

    void EmitFieldEnum(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);

    bool HasDispose(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
    void EmitDisposeBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);

    void EmitAssignComponentBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context);
}
