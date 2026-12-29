using System.ComponentModel;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Entities;

/// <exclude />
/// <summary>
/// How generated RPC code sends an archetype or a mixin: as its entity's network id, the way a component sends a stored entity,
/// looked up again where the handler runs.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RpcShapeSerializationHelper
{
    /// <exception cref="InvalidOperationException">There is no live networked entity behind the shape.</exception>
    public static void Write<T>(NetDataWriter writer, in T shape, string parameter) where T : struct, IArchetypeQueryable
        => RpcEntitySerializationHelper.NetworkIdOf(shape, parameter).Serialize(writer);

    /// <exception cref="InvalidOperationException">The shape is not null and there is no live networked entity behind it.</exception>
    public static void WriteOptional<T>(NetDataWriter writer, in T? shape, string parameter) where T : struct, IArchetypeQueryable
    {
        if (shape is { } present)
            Write(writer, present, parameter);
        else
            default(NetworkId).Serialize(writer);
    }

    /// <summary>Reads a parameter and finds its entity.</summary>
    /// <param name="valid">False when the entity is not here or is not a <typeparamref name="T"/>. The shape is then the default.</param>
    /// <param name="invalidLevel">What to log that at.</param>
    /// <returns>False when the message is broken.</returns>
    public static bool TryRead<T>(
        RpcBase handlers, NetDataReader reader, out T shape, out bool valid,
        LogLevel invalidLevel = LogLevel.None, string handler = "", string parameter = "")
        where T : struct, IArchetypeQueryable
        => TryRead(handlers.Entities, handlers.Logger, reader, out shape, out valid, invalidLevel, handler, parameter);

    /// <inheritdoc cref="TryRead{T}(RpcBase, NetDataReader, out T, out bool, LogLevel, string, string)"/>
    /// <remarks>What was sent as null arrives as null, which is valid.</remarks>
    public static bool TryReadOptional<T>(
        RpcBase handlers, NetDataReader reader, out T? shape, out bool valid,
        LogLevel invalidLevel = LogLevel.None, string handler = "", string parameter = "")
        where T : struct, IArchetypeQueryable
        => TryReadOptional(handlers.Entities, handlers.Logger, reader, out shape, out valid, invalidLevel, handler, parameter);

    internal static bool TryRead<T>(
        IEntityApi api, ILogger logger, NetDataReader reader, out T shape, out bool valid,
        LogLevel invalidLevel, string handler, string parameter)
        where T : struct, IArchetypeQueryable
    {
        shape = default;
        valid = false;
        if (!reader.TryGetNetworkId(out var id))
            return false;

        valid = TryFind(api, logger, id, out shape, invalidLevel, handler, parameter);
        return true;
    }

    internal static bool TryReadOptional<T>(
        IEntityApi api, ILogger logger, NetDataReader reader, out T? shape, out bool valid,
        LogLevel invalidLevel, string handler, string parameter)
        where T : struct, IArchetypeQueryable
    {
        shape = null;
        valid = false;
        if (!reader.TryGetNetworkId(out var id))
            return false;

        if (id == default)
        {
            valid = true;
            return true;
        }

        valid = TryFind(api, logger, id, out T found, invalidLevel, handler, parameter);
        if (valid)
            shape = found;

        return true;
    }

    private static bool TryFind<T>(
        IEntityApi api, ILogger logger, NetworkId id, out T shape, LogLevel invalidLevel, string handler, string parameter)
        where T : struct, IArchetypeQueryable
    {
        shape = default;
        if (id != default
            && api.TryFindByIndex<MetadataComponent, NetworkId>(id, out var entity)
            && new EntityHandle(entity, api).TryAs(out shape))
        {
            return true;
        }

        if (invalidLevel != LogLevel.None)
        {
            logger.Log(
                invalidLevel, "Skipped {Handler}: its {Parameter} names {Entity}, which is not here as a {Shape}",
                handler, parameter, id == default ? "no entity" : $"entity {id}", typeof(T).Name);
        }

        return false;
    }
}
