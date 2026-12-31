using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>An archetype or a mixin, sent as its entity's network id. It is looked up as it is read.</summary>
internal sealed class ShapeRpcParameterImpl : CSharpRpcParameterImplBase
{
    private const string Serialization = "global::ReadyM.SDK.Entities.RpcShapeSerializationHelper";

    public override bool Supports(ITypeSymbol type)
        => RpcEntityParams.IsShape(type, out _, out _);

    public override IEnumerable<ITypeSymbol> Values(ITypeSymbol type)
        => [];

    public override void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context)
        => context.AppendLine($"{Serialization}.Write{Optional(type)}(__writer, {context.Name}, in SerializationContext);");

    public override void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        var (mode, level) = InvalidArg(context.Parameter);
        var valid = mode == RpcArgMode.InvalidAsDefault ? "_" : $"var {Valid(context)}";
        var report = mode == RpcArgMode.Report
            ? $", (global::Microsoft.Extensions.Logging.LogLevel){level}, \"{context.Handler}\", \"{context.Name}\""
            : string.Empty;

        context.AppendLine($"__ok &= {context.Side.ShapeReader}.TryRead{Optional(type)}(this, __reader, out {NameOf(type)} {context.Name}, out {valid}{report});");
    }

    public override void EmitCheck(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        if (InvalidArg(context.Parameter).Mode == RpcArgMode.InvalidAsDefault)
            return;

        context.AppendLine($"if (!{Valid(context)})");
        using (context.WithIndent())
        {
            context.AppendLine(context.Side.Leave);
        }
    }

    private static string Valid(CSharpEmitRpcParameterContext context)
        => $"__{context.Name}Valid";

    private static string Optional(ITypeSymbol type)
        => RpcEntityParams.IsShape(type, out _, out var optional) && optional ? "Optional" : string.Empty;

    private static (RpcArgMode Mode, int Level) InvalidArg(IParameterSymbol parameter)
        => InvalidArgAttribute(parameter) is { ConstructorArguments: { Length: 2 } arguments }
            ? ((RpcArgMode)Convert.ToInt32(arguments[0].Value), Convert.ToInt32(arguments[1].Value))
            : (RpcArgMode.InvalidAsDefault, 0);

    public static AttributeData? InvalidArgAttribute(IParameterSymbol parameter)
        => parameter.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "ReadyM.SDK.Attributes.RpcInvalidArgAttribute");

    /// <summary>Mirrors <c>ReadyM.SDK.Attributes.RpcArgMode</c>, which a generator cannot reference.</summary>
    private enum RpcArgMode
    {
        InvalidAsDefault = 0,
        Skip = 1,
        Report = 2,
    }
}
