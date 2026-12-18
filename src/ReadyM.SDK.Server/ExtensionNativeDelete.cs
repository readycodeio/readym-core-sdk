using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server;

/// <summary>Runs the delete handlers for every entity the host is about to delete, whoever asked for it.</summary>
internal sealed class ExtensionNativeDelete(IEntityApi api, EntityHandlerRegistry handlers)
{
    public void Run(RawEntity entity) => handlers.Deleting(new EntityHandle(entity, api));
}
