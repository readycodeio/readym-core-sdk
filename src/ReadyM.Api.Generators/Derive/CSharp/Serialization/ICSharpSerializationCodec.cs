using System;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization;

/// <summary>
/// The format: every line that writes or reads a value comes from here, one codec per format. It is told what to write by the
/// method an impl calls. It never decides whether a type is supported and never looks at what kind of type it was given, so a
/// new kind of type that writes itself needs no edit here.
/// </summary>
internal interface ICSharpSerializationCodec
{
    void WritePrimitive(CSharpEmitSerializeContext context);
    void ReadPrimitive(CSharpEmitDeserializeContext context);

    void WriteEnum(CSharpEmitSerializeContext context);
    void ReadEnum(CSharpEmitDeserializeContext context);

    void WriteNativeString(CSharpEmitSerializeContext context);
    void ReadNativeString(CSharpEmitDeserializeContext context);

    /// <summary>A value that writes and reads itself, through the format's own method.</summary>
    void WriteSerializable(CSharpEmitSerializeContext context);
    void ReadSerializable(CSharpEmitDeserializeContext context);

    /// <summary>Frames a list and iterates its elements; <paramref name="emitElement"/> writes one element.</summary>
    void SerializeCollection(CSharpEmitSerializeContext context, string sourceVar, string iterVar, Action emitElement);

    /// <summary>Frames a list and loops; <paramref name="emitElement"/> reads and adds one element.</summary>
    void DeserializeCollection(CSharpEmitDeserializeContext context, string targetVar, Action emitElement);

    /// <summary>
    /// Frames a dictionary. The codec declares the key/value locals from <paramref name="iterVar"/> and calls the
    /// emit callbacks; a keyed format can wrap each entry so its reader advances one entry at a time.
    /// </summary>
    void SerializeDictionary(
        CSharpEmitSerializeContext context, string sourceVar, string iterVar,
        string keyVar, string valueVar, Action emitKey, Action emitValue);

    void DeserializeDictionary(
        CSharpEmitDeserializeContext context, string targetVar,
        string keyVar, string keyTypeFqn, Action emitKeyRead,
        string valueVar, string valueTypeFqn, Action emitValueRead);
}
