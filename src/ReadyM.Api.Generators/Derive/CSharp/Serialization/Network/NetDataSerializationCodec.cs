using System;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

// The names are those of the method written into. A read leaves its answer in the local "ok", which is false once any part of the message is broken
internal sealed class NetDataSerializationCodec(
    string writer = "writer", string reader = "reader", string networkContext = "context", string ok = "ok") : ICSharpSerializationCodec
{
    public void WritePrimitive(CSharpEmitSerializeContext context)
        => context.AppendLine($"{writer}.Put({context.State.CurrentVar});");

    public void ReadPrimitive(CSharpEmitDeserializeContext context)
    {
        var readMethod = SerializationHelper.GetTryReadMethod(context.State.CurrentType.SpecialType);
        context.AppendLine($"{ok} &= {reader}.{readMethod}(out {context.State.CurrentVar});");
    }

    public void WriteEnum(CSharpEmitSerializeContext context)
    {
        var baseType = SerializationHelper.GetEnumBaseType(context.State.CurrentType);
        var baseTypeName = SerializationHelper.GetSpecialTypeCSharpName(baseType);
        context.AppendLine($"{writer}.Put(({baseTypeName}){context.State.CurrentVar});");
    }

    public void ReadEnum(CSharpEmitDeserializeContext context)
    {
        var baseType = SerializationHelper.GetEnumBaseType(context.State.CurrentType);
        var readMethod = SerializationHelper.GetTryReadMethod(baseType);
        var rawVar = context.MethodState.NewVarName("raw");
        context.AppendLine($"{ok} &= {reader}.{readMethod}(out var {rawVar});");
        context.AppendLine($"{context.State.CurrentVar} = ({context.State.CurrentType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}){rawVar};");
    }

    public void WriteNativeString(CSharpEmitSerializeContext context)
    {
        context.State.ModuleState.AddUsing("ReadyM.Native.Serialization");
        context.AppendLine($"{context.State.CurrentVar}.Serialize({writer});");
    }

    public void ReadNativeString(CSharpEmitDeserializeContext context)
    {
        context.State.ModuleState.AddUsing("ReadyM.Native.Serialization");
        context.AppendLine($"{ok} &= {context.State.CurrentVar}.TryDeserialize({reader});");
    }

    public void WriteSerializable(CSharpEmitSerializeContext context)
        => context.AppendLine($"{context.State.CurrentVar}.WriteNetwork({writer}, in {networkContext});");

    public void ReadSerializable(CSharpEmitDeserializeContext context)
        => context.AppendLine($"{ok} &= {context.State.CurrentVar}.TryReadNetwork({reader}, in {networkContext});");

    public void SerializeCollection(CSharpEmitSerializeContext context, string sourceVar, string iterVar, Action emitElement)
    {
        var countVar = context.MethodState.NewVarName("count");
        context.AppendLine($"var {countVar} = {sourceVar}.IsCreated ? {sourceVar}.Count : 0;");
        context.AppendLine($"{writer}.Put({countVar});");
        context.AppendLine($"if ({countVar} > 0)");
        using (context.WithCodeBlock())
        {
            context.AppendLine($"foreach (var {iterVar} in {sourceVar})");
            using (context.WithCodeBlock())
            {
                emitElement();
            }
        }
    }

    public void DeserializeCollection(CSharpEmitDeserializeContext context, string targetVar, Action emitElement)
    {
        var indexVar = context.MethodState.NewVarName("index");
        var countVar = context.MethodState.NewVarName("count");
        context.AppendLine($"{ok} &= {reader}.TryGetCount(out var {countVar});");
        context.AppendLine($"{targetVar}.Clear();");
        context.AppendLine($"for (var {indexVar} = 0; {ok} && {indexVar} < {countVar}; {indexVar}++)");
        using (context.WithCodeBlock())
        {
            emitElement();
        }
    }

    public void SerializeDictionary(
        CSharpEmitSerializeContext context, string sourceVar, string iterVar,
        string keyVar, string valueVar, Action emitKey, Action emitValue)
    {
        var countVar = context.MethodState.NewVarName("count");
        context.AppendLine($"var {countVar} = {sourceVar}.IsCreated ? {sourceVar}.Count : 0;");
        context.AppendLine($"{writer}.Put({countVar});");
        context.AppendLine($"if ({countVar} > 0)");
        using (context.WithCodeBlock())
        {
            context.AppendLine($"foreach (var {iterVar} in {sourceVar})");
            using (context.WithCodeBlock())
            {
                context.AppendLine($"var {keyVar} = {iterVar}.Key;");
                context.AppendLine($"var {valueVar} = {iterVar}.Value;");
                emitKey();
                emitValue();
            }
        }
    }

    public void DeserializeDictionary(
        CSharpEmitDeserializeContext context, string targetVar,
        string keyVar, string keyTypeFqn, Action emitKeyRead,
        string valueVar, string valueTypeFqn, Action emitValueRead)
    {
        var indexVar = context.MethodState.NewVarName("index");
        var countVar = context.MethodState.NewVarName("count");
        context.AppendLine($"{ok} &= {reader}.TryGetCount(out var {countVar});");
        context.AppendLine($"{targetVar}.Clear();");
        context.AppendLine($"for (var {indexVar} = 0; {ok} && {indexVar} < {countVar}; {indexVar}++)");
        using (context.WithCodeBlock())
        {
            context.AppendLine($"var {keyVar} = default({keyTypeFqn});");
            context.AppendLine($"var {valueVar} = default({valueTypeFqn});");
            emitKeyRead();
            emitValueRead();
            context.AppendLine($"{targetVar}.Add({keyVar}, {valueVar});");
        }
    }

    /// <summary>Writes an IReadOnlyList, or null as an empty one.</summary>
    public void SerializeList(CSharpEmitSerializeContext context, string sourceVar, Action<string> emitElement)
    {
        var indexVar = context.MethodState.NewVarName("index");
        var countVar = context.MethodState.NewVarName("count");
        var itemVar = context.MethodState.NewVarName("item");
        context.AppendLine($"var {countVar} = {sourceVar}?.Count ?? 0;");
        context.AppendLine($"{writer}.Put({countVar});");
        context.AppendLine($"for (var {indexVar} = 0; {indexVar} < {countVar}; {indexVar}++)");
        using (context.WithCodeBlock())
        {
            context.AppendLine($"var {itemVar} = {sourceVar}[{indexVar}];");
            emitElement(itemVar);
        }
    }

    /// <summary>Writes an IReadOnlyDictionary, or null as an empty one.</summary>
    public void SerializeDictionary(
        CSharpEmitSerializeContext context, string sourceVar, string keyTypeFqn, string valueTypeFqn, Action<string, string> emitItem)
    {
        var itemVar = context.MethodState.NewVarName("d");
        var keyVar = context.MethodState.NewVarName("key");
        var valueVar = context.MethodState.NewVarName("value");
        context.AppendLine($"{writer}.Put({sourceVar}?.Count ?? 0);");
        context.AppendLine($"foreach (var {itemVar} in new global::ReadyM.Api.Multiplayer.Serialization.DictionaryItems<{keyTypeFqn}, {valueTypeFqn}>({sourceVar}))");
        using (context.WithCodeBlock())
        {
            context.AppendLine($"var {keyVar} = {itemVar}.Key;");
            context.AppendLine($"var {valueVar} = {itemVar}.Value;");
            emitItem(keyVar, valueVar);
        }
    }

    /// <summary>Reads into a Dictionary. A key that is there twice, which no sender writes, keeps its last value.</summary>
    public void DeserializeDictionary(
        CSharpEmitDeserializeContext context, string targetVar, string keyTypeFqn, string valueTypeFqn, Action<string, string> emitItem)
    {
        var keyVar = context.MethodState.NewVarName("key");
        var valueVar = context.MethodState.NewVarName("value");
        DeserializeCollection(context, targetVar, () =>
        {
            context.AppendLine($"var {keyVar} = default({keyTypeFqn});");
            context.AppendLine($"var {valueVar} = default({valueTypeFqn});");
            emitItem(keyVar, valueVar);
            context.AppendLine($"{targetVar}[{keyVar}] = {valueVar};");
        });
    }
}
