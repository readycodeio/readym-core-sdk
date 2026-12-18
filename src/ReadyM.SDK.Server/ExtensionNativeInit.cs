using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server;

/// <summary>Runs for every entity the AOT side creates: native inits, and for a local one the create handlers.</summary>
internal sealed class ExtensionNativeInit(IEntityApi api, EntityHandlerRegistry handlers, IComponentsById components)
{
    /// <param name="local">False for an entity that was created elsewhere and was replicated here.</param>
    public void Run(RawEntity entity, bool local)
    {
        handlers.InitNativeIfPresent(entity.Id, components);

        // An entity replicated here ran its create handlers where it was created
        if (local)
            handlers.RunCreateHandlers(new EntityHandle(entity, api));
    }
}
