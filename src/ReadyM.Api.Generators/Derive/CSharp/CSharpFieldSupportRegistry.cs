using System.Text;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp.FieldSupport;
using ReadyM.Api.Generators.Derive.CSharp.RpcParameters;
using ReadyM.Api.Generators.Derive.CSharp.Serialization;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Common;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Save;

namespace ReadyM.Api.Generators.Derive.CSharp;

/// <summary>
/// The impls each generator picks from, over four separate jobs. <see cref="ICSharpFieldTypeSupportImpl"/> decides how a field
/// behaves in a component, <see cref="ICSharpTypeSerializationImpl"/> what kind of type a value is and what it is made of, and
/// <see cref="ICSharpSerializationCodec"/> the lines that write and read it. <see cref="ICSharpRpcParameterImpl"/> decides how an
/// RPC hands a parameter to its handler. None of them answers a question of another.
/// </summary>
/// <remarks>
/// A visitor is built over exactly the impls its side needs: the common ones plus its own. Whether a side can write a type is
/// therefore whether its list has an impl for it, and the items of a collection are looked up in the same list. A new kind of
/// type is a new impl in a list; a new concern is a new hierarchy that hands types to the serialization one.
/// </remarks>
internal class CSharpFieldSupportRegistry
{
    private static readonly ICSharpFieldTypeSupportImpl[] CSharpFieldSupportImpls =
    [
        new PrimitiveFieldTypeSupportImpl(),
        new EnumFieldTypeSupportImpl(),
        new VectorLikeFieldTypeSupportImpl(),
        new EntityFieldTypeSupportImpl(),
        new NativeStringFieldTypeSupportImpl(),
        new NativeDictionaryFieldTypeSupportImpl(),
        new NativeListFieldTypeSupportImpl(),
        new NativeContainerFieldTypeSupportImpl(),
        new DeltaEquatableFieldTypeSupportImpl(),
        new EquatableFieldTypeSupportImpl(),
    ];

    private static readonly ICSharpTypeSerializationImpl[] CommonValueSerializationImpls =
    [
        new PrimitiveSerializationImpl(),
        new EnumSerializationImpl(),
        new VectorLikeSerializationImpl(),
        new NativeStringSerializationImpl(),
        new EntityReferenceSerializationImpl(),
    ];

    // Their memory belongs to whoever holds the collection, so only a component can have one as a field
    private static readonly ICSharpTypeSerializationImpl[] CommonCollectionSerializationImpls =
    [
        new NativeListSerializationImpl(),
        new NativeDictionarySerializationImpl(),
    ];

    private static readonly ICSharpTypeSerializationImpl[] CommonNetworkSerializationImpls =
    [
        ..CommonValueSerializationImpls,
        new NetworkSerializableSerializationImpl(),
        new IdSerializationImpl(),
    ];

    /// <summary>What a value or an RPC parameter is made of. Only here may one be nullable: a component's field cannot.</summary>
    internal static readonly ICSharpTypeSerializationImpl[] NetworkValueSerializationImpls =
    [
        ..CommonNetworkSerializationImpls,
        new NullableSerializationImpl(),
    ];

    internal static readonly ICSharpTypeSerializationImpl[] NetworkSerializationImpls =
    [
        ..CommonNetworkSerializationImpls,
        ..CommonCollectionSerializationImpls,
    ];

    internal static readonly ICSharpTypeSerializationImpl[] SaveSerializationImpls =
    [
        ..CommonValueSerializationImpls,
        ..CommonCollectionSerializationImpls,
        new SaveSerializableSerializationImpl(),
    ];

    private static readonly ICSharpRpcParameterImpl[] RpcParameterImpls =
    [
        new ShapeRpcParameterImpl(),
        new NativeListRpcParameterImpl(),
        new NativeDictionaryRpcParameterImpl(),
        new ReadOnlyListRpcParameterImpl(),
        new ReadOnlyDictionaryRpcParameterImpl(),
        new ValueRpcParameterImpl(),
    ];

    internal static readonly ICSharpSerializationCodec NetDataCodec = new NetDataSerializationCodec();
    internal static readonly ICSharpSerializationCodec InternedNetDataCodec = new InternedNetDataSerializationCodec(NetDataCodec);
    internal static readonly ICSharpSerializationCodec SaveCodec = new SaveSerializationCodec();

    internal static readonly DeriveTypeSupportVisitorBase<ICSharpFieldTypeSupportImpl> FieldTypeSupportVisitor = new(
        CSharpFieldSupportImpls,
        new FallbackFieldTypeSupportImpl()
    );

    internal static readonly DeriveTypeSupportVisitor<ICSharpTypeSerializationImpl, CSharpEmitSerializeContext> NetworkSerializeVisitor = new(
        NetworkSerializationImpls,
        new NetworkFallbackTypeSerializationImpl()
    );

    internal static readonly DeriveTypeSupportVisitor<ICSharpTypeSerializationImpl, CSharpEmitDeserializeContext> NetworkDeserializeVisitor = new(
        NetworkSerializationImpls,
        new NetworkFallbackTypeSerializationImpl()
    );

    internal static readonly DeriveTypeSupportVisitor<ICSharpTypeSerializationImpl, CSharpEmitSerializeContext> NetworkValueSerializeVisitor = new(
        NetworkValueSerializationImpls,
        new NetworkFallbackTypeSerializationImpl()
    );

    internal static readonly DeriveTypeSupportVisitor<ICSharpTypeSerializationImpl, CSharpEmitDeserializeContext> NetworkValueDeserializeVisitor = new(
        NetworkValueSerializationImpls,
        new NetworkFallbackTypeSerializationImpl()
    );

    internal static readonly DeriveTypeSupportVisitor<ICSharpTypeSerializationImpl, CSharpEmitSerializeContext> SaveSerializeVisitor = new(
        SaveSerializationImpls,
        new FallbackTypeSerializationImpl()
    );

    internal static readonly DeriveTypeSupportVisitor<ICSharpTypeSerializationImpl, CSharpEmitDeserializeContext> SaveDeserializeVisitor = new(
        SaveSerializationImpls,
        new FallbackTypeSerializationImpl()
    );

    internal static readonly DeriveTypeSupportVisitorBase<ICSharpRpcParameterImpl> RpcParameterVisitor = new(
        RpcParameterImpls,
        new ValueRpcParameterImpl()
    );
}
