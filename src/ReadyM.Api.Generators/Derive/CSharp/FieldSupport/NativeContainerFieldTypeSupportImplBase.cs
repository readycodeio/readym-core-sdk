using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.FieldSupport;

internal abstract class NativeContainerFieldTypeSupportImplBase : CSharpFieldTypeSupportImplBase
{
    protected override void EmitEqualCheck(ITypeSymbol symbol, CSharpEmitFieldSupportContext context)
        => context.Append($"{context.State.CurrentVar}.IsCreated && {context.State.CurrentVar}.Equals(value)");

    protected override void EmitAssign(ITypeSymbol symbol, CSharpEmitFieldSupportContext context)
    {
        // NOTE: No ownership transfer, this is copying the contents
        context.AppendLine($"{context.State.CurrentVar}.TryCreate(global::ReadyM.Native.LowLevel.AllocatorKind.Default);");
        context.AppendLine($"{context.State.CurrentVar}.Assign(value);");
    }

    public override void EmitAssignComponentBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context)
    {
        context.AppendLine($"Set{context.Member.GeneratedPropertyName}(value.{context.State.CurrentVar});");
    }

    public override string EmitDeserializeTarget(ITypeSymbol symbol, CSharpEmitFieldSupportContext context)
        => context.ClassState.AddTempThreadStatic(symbol);

    public override void EmitDeserializeBody(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, string target)
    {
        context.AppendLine($"{target}.TryCreate(global::ReadyM.Native.LowLevel.AllocatorKind.Default);");
        base.EmitDeserializeBody(symbol, context, target);
    }

    protected override void EmitAssignRead(ITypeSymbol symbol, CSharpEmitFieldSupportContext context, string target)
        => context.AppendLine($"Set{context.Member.GeneratedPropertyName}({target});");
}
