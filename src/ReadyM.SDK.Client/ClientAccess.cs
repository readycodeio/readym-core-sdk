using ReadyM.Api.Mapping.Data;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Client;

/// <summary>What only the client can ask of an entity handle: the handle itself has no such question.</summary>
internal static class ClientAccess
{
    internal static bool Allows(in EntityHandle handle, Type component, WriteKind kind)
        => Api(handle).Allows(handle.RawEntity, component, kind);

    internal static bool ShouldApplyToGame(in EntityHandle handle, Type component)
        => Api(handle).ShouldApplyToGame(handle.RawEntity, component);

    private static IClientEntityApi Api(in EntityHandle handle)
        => handle.Api switch
        {
            IClientEntityApi api => api,

            // A handle with no api has nothing to ask.
            null => throw new NullReferenceException($"{handle} holds no entity api"),

            _ => throw new InvalidOperationException($"{handle} does not belong to a client world")
        };
}
