using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp.Serialization;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

internal sealed class CSharpEmitRpcParameterContext(CSharpEmitState state, IParameterSymbol parameter, string rpc, RpcSide side)
    : CSharpEmitContextBase(state)
{
    // Prefixed, because every other name in the method comes from the contract
    public static readonly NetDataSerializationCodec Codec = new("__writer", "__reader", "SerializationContext", "__ok");

    public readonly IParameterSymbol Parameter = parameter;

    public readonly RpcSide Side = side;

    public string Name => Parameter.Name;

    public string Handler => $"{Side.ClassName}.On{rpc}";

    public string Buffer => $"__{rpc}_{Name}";

    public CSharpEmitSerializeContext SerializeContext { get; } = new(
        state, CSharpFieldSupportRegistry.NetworkValueSerializeVisitor, Codec, $"{rpc}.{parameter.Name}");

    public CSharpEmitDeserializeContext DeserializeContext { get; } = new(
        state, CSharpFieldSupportRegistry.NetworkValueDeserializeVisitor, Codec, $"{rpc}.{parameter.Name}");
}

/// <summary>What differs between the client's half of an RPC class and the server's.</summary>
/// <param name="className">The class the mod wrote.</param>
/// <param name="shapeReader">The helper that reads a shape for this side's handler base.</param>
/// <param name="leave">The statement that leaves the handler out.</param>
internal sealed class RpcSide(string className, string shapeReader, string leave)
{
    public readonly string ClassName = className;
    public readonly string ShapeReader = shapeReader;
    public readonly string Leave = leave;
}
