using System;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

/// <summary>
/// The network codec for a field marked [Interned]: strings go through InternedStringSerializationExtensions, everything else is unchanged.
/// </summary>
internal sealed class InternedNetDataSerializationCodec(ICSharpSerializationCodec inner) : ICSharpSerializationCodec
{
    private const string InternedStringSerialization = "global::ReadyM.Api.Multiplayer.Interning.InternedStringSerializationExtensions";

    public void WriteNativeString(CSharpEmitSerializeContext context)
        => context.AppendLine($"{InternedStringSerialization}.SerializeInterned(in {context.State.CurrentVar}, writer, in context);");

    public void ReadNativeString(CSharpEmitDeserializeContext context)
        => context.AppendLine($"ok &= {InternedStringSerialization}.TryDeserializeInterned(ref {context.State.CurrentVar}, reader, in context);");

    public void WritePrimitive(CSharpEmitSerializeContext context) => inner.WritePrimitive(context);
    public void ReadPrimitive(CSharpEmitDeserializeContext context) => inner.ReadPrimitive(context);

    public void WriteEnum(CSharpEmitSerializeContext context) => inner.WriteEnum(context);
    public void ReadEnum(CSharpEmitDeserializeContext context) => inner.ReadEnum(context);

    public void WriteSerializable(CSharpEmitSerializeContext context) => inner.WriteSerializable(context);
    public void ReadSerializable(CSharpEmitDeserializeContext context) => inner.ReadSerializable(context);

    public void SerializeCollection(CSharpEmitSerializeContext context, string sourceVar, string iterVar, Action emitElement)
        => inner.SerializeCollection(context, sourceVar, iterVar, emitElement);

    public void DeserializeCollection(CSharpEmitDeserializeContext context, string targetVar, Action emitElement)
        => inner.DeserializeCollection(context, targetVar, emitElement);

    public void SerializeDictionary(
        CSharpEmitSerializeContext context, string sourceVar, string iterVar,
        string keyVar, string valueVar, Action emitKey, Action emitValue)
        => inner.SerializeDictionary(context, sourceVar, iterVar, keyVar, valueVar, emitKey, emitValue);

    public void DeserializeDictionary(
        CSharpEmitDeserializeContext context, string targetVar,
        string keyVar, string keyTypeFqn, Action emitKeyRead,
        string valueVar, string valueTypeFqn, Action emitValueRead)
        => inner.DeserializeDictionary(context, targetVar, keyVar, keyTypeFqn, emitKeyRead, valueVar, valueTypeFqn, emitValueRead);
}
