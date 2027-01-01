using System;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Mapping.Events;

internal static class EventContextExtensions
{
    /// <summary>
    /// The entity a native event goes with. False without a log line for the default context, an actor without an
    /// entity: only the game side can name it, and does when it raises the event. False with an error for an entity that
    /// no longer exists.
    /// </summary>
    public static bool TryGetEventContext(this EntityStore world, RawEntity context, int eventId, Type eventType, ILogger logger, out Entity entity)
    {
        entity = default;
        if (context == default)
            return false;

        entity = world.GetEntityByRawEntity(context);
        if (!entity.IsNull)
            return true;

        logger.LogError("Entity context {Context} of native event with id {EventId} and type {EventType} no longer exists", context, eventId, eventType.FullName);
        return false;
    }
}
