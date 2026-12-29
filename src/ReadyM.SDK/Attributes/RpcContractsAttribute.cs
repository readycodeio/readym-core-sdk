namespace ReadyM.SDK.Attributes;

/// <summary>
/// Marks the class as containing RPC contracts.
/// Each must be a <c>public static partial void</c> method with serializable parameters.
/// Each must be annotated with one of the direction attributes:<br/>
/// * <see cref="ClientToServerAttribute"/><br/>
/// * <see cref="ServerToClientAttribute"/>
/// * <see cref="ClientToClientsAttribute"/>
/// </summary>
/// <remarks>
/// A parameter is a primitive, a string, an enum, a vector, an id, a struct that implements <c>INetworkSerializable</c>, or a
/// networked archetype or mixin, for which <see cref="RpcInvalidArgAttribute"/> says what happens when its entity is not here.
/// Any of them may be nullable, and null arrives as null, except that a null string arrives as an empty one.
/// <br/>
/// A collection is <c>IReadOnlyList&lt;T&gt;</c>, <c>IReadOnlyDictionary&lt;K, V&gt;</c>, <c>NativeList&lt;T&gt;.ReadOnly</c> or
/// <c>NativeDictionary&lt;K, V, H&gt;.ReadOnly</c>. The handler gets it only for the duration of the call: the same memory is
/// filled again by the next message, so copy a collection to keep it. Its items may be nullable too, but not the keys of a
/// dictionary. A collection that is null arrives as an empty one.
/// </remarks>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RpcContractsAttribute : Attribute;
