using System;
using System.ComponentModel;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Entities;

/// <exclude />
/// <summary>
/// How generated event code sends a shape: as its entity's network id behind a presence byte, looked up again where the event is
/// handled. The generator only lets shapes through that can be on the network.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RpcEntitySerializationHelper
{
    private const byte Absent = 0;
    private const byte Present = 1;

    /// <exception cref="InvalidOperationException">There is no live networked entity behind the shape.</exception>
    public static void Write<T>(NetDataWriter writer, in T shape, string parameter) where T : struct, IArchetypeQueryable
    {
        writer.Put(Present);
        NetworkIdOf(shape, parameter).Serialize(writer);
    }

    /// <exception cref="InvalidOperationException">The shape is not null and there is no live networked entity behind it.</exception>
    public static void WriteOptional<T>(NetDataWriter writer, in T? shape, string parameter) where T : struct, IArchetypeQueryable
    {
        if (shape is not { } present)
        {
            writer.Put(Absent);
            return;
        }

        Write(writer, present, parameter);
    }

    /// <summary>Reads a required member and finds the entity it names, as <typeparamref name="T"/>.</summary>
    /// <returns>False, with a warning logged, when this end has no such entity or it is not a <typeparamref name="T"/>.</returns>
    internal static bool TryRead<T>(IEntityApi api, ILogger logger, NetDataReader reader, out T shape, string handler, string parameter)
        where T : struct, IArchetypeQueryable
    {
        var id = ReadId(reader);

        if (id is { } named && TryFind(api, named, out shape))
            return true;

        Skipped<T>(logger, id, handler, parameter);
        shape = default;
        return false;
    }

    /// <summary>Reads an optional member and finds the entity it names, as <typeparamref name="T"/>, or null when it was sent as null.</summary>
    /// <returns>False, with a warning logged, when it names an entity this end does not have or that is not a <typeparamref name="T"/>.</returns>
    internal static bool TryReadOptional<T>(IEntityApi api, ILogger logger, NetDataReader reader, out T? shape, string handler, string parameter)
        where T : struct, IArchetypeQueryable
    {
        if (ReadId(reader) is not { } id)
        {
            shape = null;
            return true;
        }

        if (TryFind(api, id, out T found))
        {
            shape = found;
            return true;
        }

        Skipped<T>(logger, id, handler, parameter);
        shape = null;
        return false;
    }

    /// <summary>Logs an event that is dropped because the message ends inside a member, or holds what the member cannot be.</summary>
    public static void LogBrokenMember(in NetworkSerializationContext context, string networkEvent, string member)
        => context.Logger.LogError("Dropped {Event}: the message is cut short or broken at its {Member}", networkEvent, member);

    /// <summary>Logs a refusal that arrives without its reason because of that.</summary>
    public static void LogBrokenReason(in NetworkSerializationContext context, string networkEvent)
        => context.Logger.LogError("{Event} was refused, but the message is cut short or broken at the reason", networkEvent);

    /// <summary>The network id a parameter was sent as, or null when it was sent as null.</summary>
    private static NetworkId? ReadId(NetDataReader reader)
    {
        if (reader.GetByte() == Absent)
            return null;

        var id = new NetworkId();
        id.Deserialize(reader);
        return id;
    }

    internal static NetworkId NetworkIdOf<T>(in T shape, string parameter) where T : struct, IArchetypeQueryable
    {
        var handle = EntityHandle.Of(shape);

        if (!handle.IsAlive() || !handle.TryGetComponent(out MetadataComponent meta))
            throw new InvalidOperationException(
                $"'{parameter}' is a {typeof(T).Name} with no live networked entity behind it, so it cannot be sent.");

        return meta.NetId;
    }

    private static bool TryFind<T>(IEntityApi api, NetworkId id, out T shape) where T : struct, IArchetypeQueryable
    {
        if (api.TryFindByIndex<MetadataComponent, NetworkId>(id, out var raw))
            return new EntityHandle(raw, api).TryAs(out shape);

        shape = default;
        return false;
    }

    private static void Skipped<T>(ILogger logger, NetworkId? id, string handler, string parameter)
        => logger.LogWarning(
            "Skipped {Handler}: its {Parameter} names {Entity}, which this end does not have as a {Shape}.",
            handler, parameter, id is { } named ? $"entity {named}" : "no entity", typeof(T).Name);
}
