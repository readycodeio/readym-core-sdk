using System.Globalization;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp;
using ReadyM.Api.Generators.Derive.CSharp.Serialization;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Common;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Save;
using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>Which types the network and saves each write, and what a type neither writes becomes.</summary>
public sealed class TypeSerializationTests(ITestOutputHelper output)
{
    /// <summary>The save attributes are internal, so the compilation carries the name of an assembly that sees them.</summary>
    private const string SeesSaveAttributes = "ReadyM.Api.Tests";

    private const string Types = """
        using Friflo.Engine.ECS;
        using LiteNetLib.Utils;
        using ReadyM.Api.Generators;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Multiplayer.Generators;
        using ReadyM.Api.Multiplayer.Serialization;
        using ReadyM.Api.Saves;
        using ReadyM.Native.Container;
        using System;
        using System.Numerics;

        namespace Mod;

        public enum Kind : byte { A, B }

        public struct NetworkOnly : INetworkSerializable, IEquatable<NetworkOnly>
        {
            public int Value;
            public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Value);
            public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context) => reader.TryGetInt(out Value);
            public readonly bool Equals(NetworkOnly other) => Value == other.Value;
        }

        public struct NetSerializable : INetSerializable, IEquatable<NetSerializable>
        {
            public int Value;
            public void Serialize(NetDataWriter writer) => writer.Put(Value);
            public void Deserialize(NetDataReader reader) => Value = reader.GetInt();
            public readonly bool Equals(NetSerializable other) => Value == other.Value;
        }

        public sealed class Reference : INetworkSerializable, IEquatable<Reference>
        {
            public int Value;
            public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Value);
            public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context) => reader.TryGetInt(out Value);
            public bool Equals(Reference? other) => Value == other?.Value;
        }

        public struct SaveOnly : ISaveSerializable, IEquatable<SaveOnly>
        {
            public int Value;
            public void WriteSave(ISaveWriter writer, in SaveSerializationContext context) => writer.Write(Value);
            public void ReadSave(ISaveReader reader, in SaveSerializationContext context) => Value = reader.ReadInt();
            public readonly bool Equals(SaveOnly other) => Value == other.Value;
        }

        [DeriveSaveSerializable]
        public partial struct DerivedSaveOnly : IEquatable<DerivedSaveOnly>
        {
            public int Value;
            public readonly bool Equals(DerivedSaveOnly other) => Value == other.Value;
        }

        public struct Plain : IEquatable<Plain>
        {
            public int Value;
            public readonly bool Equals(Plain other) => Value == other.Value;
        }

        public struct NoSupport
        {
            public int Value;
        }

        """;

    public static TheoryData<string, Type?, Type?> Support => new()
    {
        { "int", typeof(PrimitiveSerializationImpl), typeof(PrimitiveSerializationImpl) },
        { "string", typeof(PrimitiveSerializationImpl), typeof(PrimitiveSerializationImpl) },
        { "char", typeof(PrimitiveSerializationImpl), typeof(PrimitiveSerializationImpl) },
        { "IntPtr", null, null },
        { "UIntPtr", null, null },
        { "Kind", typeof(EnumSerializationImpl), typeof(EnumSerializationImpl) },
        { "Vector3", typeof(VectorLikeSerializationImpl), typeof(VectorLikeSerializationImpl) },
        { "NativeString64", typeof(NativeStringSerializationImpl), typeof(NativeStringSerializationImpl) },
        { "NativeList<int>", typeof(NativeListSerializationImpl), typeof(NativeListSerializationImpl) },
        { "NativeDictionary<byte, int, ByteHash>", typeof(NativeDictionarySerializationImpl), typeof(NativeDictionarySerializationImpl) },
        { "NetworkOnly", typeof(NetworkSerializableSerializationImpl), null },
        { "PlayerId", typeof(IdSerializationImpl), null },
        { "AreaId", typeof(IdSerializationImpl), null },
        { "CellId", typeof(IdSerializationImpl), null },
        { "DimensionId", typeof(IdSerializationImpl), null },
        { "FullAreaId", typeof(IdSerializationImpl), null },
        { "FullCellId", typeof(IdSerializationImpl), null },
        { "NetSerializable", null, null },
        { "Reference", null, null },
        { "SaveOnly", null, typeof(SaveSerializableSerializationImpl) },
        { "DerivedSaveOnly", null, typeof(SaveSerializableSerializationImpl) },
        { "RawEntity", typeof(EntityReferenceSerializationImpl), typeof(EntityReferenceSerializationImpl) },
        { "Entity", null, null },
        { "Plain", null, null },
        { "int?", null, null },
        { "PlayerId?", null, null },
    };

    [Theory]
    [MemberData(nameof(Support))]
    public void Each_side_supports_the_types_its_list_has_an_impl_for(string type, Type? network, Type? save)
    {
        var compilation = SourceGeneratorTestHelper.CreateCompilation(
            [("TestInput.cs", Types + $"public struct Holder {{ public {type} Value; }}")],
            output,
            assemblyName: SeesSaveAttributes);
        var symbol = ((IFieldSymbol)compilation.GetTypeByMetadataName("Mod.Holder")!.GetMembers("Value").Single()).Type;

        Assert.Equal(network is null ? [] : [network], Supporting(CSharpFieldSupportRegistry.NetworkSerializationImpls, symbol));
        Assert.Equal(save is null ? [] : [save], Supporting(CSharpFieldSupportRegistry.SaveSerializationImpls, symbol));
    }

    private static Type[] Supporting(ICSharpTypeSerializationImpl[] impls, ITypeSymbol type)
        => [.. impls.Where(impl => impl.Supports(type)).Select(impl => impl.GetType())];

    [Theory]
    [InlineData("RawEntity")]
    [InlineData("NativeList<RawEntity>")]
    [InlineData("NativeDictionary<byte, RawEntity, ByteHash>")]
    public void A_stored_entity_is_sent_and_saved(string type)
    {
        Assert.Empty(NetworkErrors(type));
        Assert.Empty(SaveErrors(type));
    }

    [Theory]
    [InlineData("SaveOnly")]
    [InlineData("DerivedSaveOnly")]
    [InlineData("NativeList<SaveOnly>")]
    public void A_save_only_type_is_saved_and_is_an_error_on_the_network(string type)
    {
        Assert.Empty(SaveErrors(type));
        AssertUnsupported(NetworkErrors(type), Element(type));
    }

    [Theory]
    [InlineData("NetworkOnly")]
    [InlineData("PlayerId")]
    [InlineData("NativeList<NetworkOnly>")]
    public void A_network_only_type_is_sent_and_is_an_error_in_a_save(string type)
    {
        Assert.Empty(NetworkErrors(type));
        AssertUnsupported(SaveErrors(type), Element(type));
    }

    [Theory]
    [InlineData("Plain", "Mod.Plain")]
    [InlineData("NetSerializable", "Mod.NetSerializable")]
    [InlineData("NoSupport", "Mod.NoSupport")]
    [InlineData("Entity", "Friflo.Engine.ECS.Entity")]
    [InlineData("IntPtr", "nint")]
    [InlineData("NativeList<Plain>", "Mod.Plain")]
    [InlineData("NativeDictionary<byte, Plain, ByteHash>", "Mod.Plain")]
    public void A_type_neither_side_supports_is_an_error_naming_the_component_and_the_field(string type, string unsupported)
    {
        AssertUnsupported(NetworkErrors(type), unsupported);
        AssertUnsupported(SaveErrors(type), unsupported);
    }

    [Theory]
    [InlineData("Reference", "Subject._value: type 'Mod.Reference' is not supported for deserialization: it is a class, and what is sent has to be a struct")]
    [InlineData("NetSerializable", "Subject._value: type 'Mod.NetSerializable' is not supported for deserialization: implement INetworkSerializable instead of INetSerializable")]
    public void What_would_make_a_type_one_that_can_be_sent_is_in_the_error_of_a_component_and_of_a_value(string type, string error)
    {
        Assert.Contains(NetworkErrors(type), message => message.Contains(error, StringComparison.Ordinal));
        Assert.Contains(ValueErrors(type), message => message.Contains(error, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("Kind")]
    [InlineData("Vector3")]
    [InlineData("NativeString64")]
    [InlineData("NetworkOnly")]
    [InlineData("RawEntity")]
    [InlineData("PlayerId")]
    [InlineData("FullCellId")]
    public void A_value_sends_what_a_component_does(string type)
        => Assert.Empty(ValueErrors(type));

    [Theory]
    [InlineData("int?")]
    [InlineData("Kind?")]
    [InlineData("Vector3?")]
    [InlineData("NativeString64?")]
    [InlineData("NetworkOnly?")]
    [InlineData("PlayerId?")]
    public void A_nullable_can_be_a_member_of_a_value_and_no_field_of_a_component(string type)
    {
        Assert.Empty(ValueErrors(type));
        Assert.NotEmpty(NetworkErrors(type));
        Assert.NotEmpty(SaveErrors(type));
    }

    [Fact]
    public void The_error_of_a_nullable_names_the_type_inside()
        => AssertUnsupported(ValueErrors("Plain?"), "Mod.Plain");

    [Theory]
    [InlineData("NativeList<int>")]
    [InlineData("NativeDictionary<byte, int, ByteHash>")]
    [InlineData("Plain")]
    [InlineData("Entity")]
    [InlineData("IntPtr")]
    public void A_value_with_a_field_that_cannot_be_sent_is_an_error_naming_both(string type)
        => Assert.Contains(ValueErrors(type), message => message.Contains("Subject._value: type '", StringComparison.Ordinal));

    private static string Element(string type)
    {
        var element = type.Replace("NativeList<", "", StringComparison.Ordinal).TrimEnd('>');
        return element == "PlayerId" ? "ReadyM.Api.Idents.PlayerId" : "Mod." + element;
    }

    private static void AssertUnsupported(string[] errors, string type)
        => Assert.Contains(errors, error => error.Contains($"Subject._value: type '{type}' is not supported", StringComparison.Ordinal));

    private string[] NetworkErrors(string type)
        => Errors($"[DeriveINetworkedComponent] public partial struct Subject {{ private {type} _value; }}");

    private string[] ValueErrors(string type)
        => Errors($"[DeriveINetworkSerializable] public partial struct Subject : INetworkSerializable {{ private {type} _value; }}");

    private string[] SaveErrors(string type)
        => Errors($"[DeriveSavableComponent] public partial struct Subject {{ private {type} _value; }}");

    private string[] Errors(string component)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("TestInput.cs", Types + component)],
            [new DeriveINetworkedComponentGenerator(), new DeriveINetworkSerializableGenerator(), new DeriveSavableComponentGenerator()],
            output,
            assemblyName: SeesSaveAttributes);

        Assert.All(result.GeneratedSyntaxTrees, tree
            => Assert.DoesNotContain("NotSupportedException", tree.ToString(), StringComparison.Ordinal));

        return
        [
            .. result.CompilationDiagnostics.Concat(result.OutputDiagnostics)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.GetMessage(CultureInfo.InvariantCulture))
        ];
    }
}
