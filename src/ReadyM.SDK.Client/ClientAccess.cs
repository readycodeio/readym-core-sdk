using System.ComponentModel;
using Friflo.Engine.ECS;
using ReadyM.Api.Mapping.Data;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Client;

/// <exclude />
/// <summary>What only the client can ask of an entity handle: the handle itself has no such question.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ClientAccess
{
    /// <summary>Writes a guess at a predictable value, inside a <c>.Predicting()</c> callback.</summary>
    /// <param name="handle">The entity, which must belong to a client world.</param>
    /// <param name="field">The field the member is stored in.</param>
    /// <param name="value">The guess.</param>
    /// <param name="member">The predictable member, as an exception names it.</param>
    public static void Predict<TComponent, TValue>(
        in EntityHandle handle,
        Field<TComponent, TValue> field,
        TValue value,
        string member)
        where TComponent : struct, INetworkedComponent
        => Api(handle).Predict(handle.RawEntity, field, value, member);

    internal static bool Allows(in EntityHandle handle, Type component, WriteKind kind)
        => Api(handle).Allows(handle.RawEntity, component, kind);

    internal static bool ShouldApplyToGame(in EntityHandle handle, Type component)
        => Api(handle).ShouldApplyToGame(handle.RawEntity, component);

    private static IClientEntityApi Api(in EntityHandle handle)
        => handle.Api switch
        {
            IClientEntityApi api => api,

            // A handle with no api failed here before as well, on the dereference of it.
            null => throw new NullReferenceException($"{handle} holds no entity api"),

            _ => throw new InvalidOperationException($"{handle} does not belong to a client world")
        };
}
