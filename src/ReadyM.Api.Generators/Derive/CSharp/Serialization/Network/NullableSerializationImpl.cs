using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

/// <summary>
/// A value that may be missing: whether it is there, and the value only when it is. It supports a nullable of any type, so the
/// build error of one that cannot be sent names the type inside.
/// </summary>
internal sealed class NullableSerializationImpl : CSharpTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => SerializationHelper.IsNullable(type, out _);

    protected override void EmitSerialize(ITypeSymbol symbol, CSharpEmitSerializeContext context)
    {
        if (!SerializationHelper.IsNullable(symbol, out var valueType))
            throw new InvalidOperationException($"Type {symbol.ToDisplayString()} is not a nullable value type");

        // No locals: a value's members are written by their own names, which a local could hide
        var sourceVar = context.State.CurrentVar;
        context.EmitSerializeVar($"{sourceVar}.HasValue", HasValueType(symbol));
        context.AppendLine($"if ({sourceVar}.HasValue)");
        using (context.WithCodeBlock())
        {
            context.EmitSerializeVar($"{sourceVar}.Value", valueType);
        }
    }

    protected override void EmitDeserialize(ITypeSymbol symbol, CSharpEmitDeserializeContext context)
    {
        if (!SerializationHelper.IsNullable(symbol, out var valueType))
            throw new InvalidOperationException($"Type {symbol.ToDisplayString()} is not a nullable value type");

        var targetVar = context.State.CurrentVar;
        var hasValueVar = context.MethodState.NewVarName("hasValue");
        var valueVar = context.MethodState.NewVarName("value");
        context.AppendLine($"var {hasValueVar} = default(bool);");
        context.EmitDeserializeVar(hasValueVar, HasValueType(symbol));
        context.AppendLine($"if ({hasValueVar})");
        using (context.WithCodeBlock())
        {
            context.AppendLine($"var {valueVar} = default({valueType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)});");
            context.EmitDeserializeVar(valueVar, valueType);
            context.AppendLine($"{targetVar} = {valueVar};");
        }
    }

    private static ITypeSymbol HasValueType(ITypeSymbol nullable)
        => nullable.GetMembers(nameof(Nullable<int>.HasValue)).OfType<IPropertySymbol>().Single().Type;
}
