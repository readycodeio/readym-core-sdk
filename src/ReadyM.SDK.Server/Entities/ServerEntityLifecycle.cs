using Friflo.Engine.ECS;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

// The server's counterpart of ClientEntityLifecycle. Only the server builds it: the client's ArchetypeRegistry raises
// these events too, and ClientEntityLifecycle already runs the handlers there.
internal sealed class ServerEntityLifecycle(
    ModArchetypeRegistry archetypes,
    IEntityApi api,
    EntityHandlerRegistry handlers,
    IComponentsById components) : IDisposable
{
    private bool _started;
    private bool _disposed;

    public void Start()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(ServerEntityLifecycle));

        if (_started)
            throw new InvalidOperationException("The server's entity lifecycle is started once.");

        _started = true;
        archetypes.EntityCreated += OnCreated;
        archetypes.EntityDeleting += OnDeleting;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (!_started)
            return;

        archetypes.EntityCreated -= OnCreated;
        archetypes.EntityDeleting -= OnDeleting;
    }

    private void OnCreated(RawEntity entity, bool local)
    {
        handlers.InitNativeIfPresent(entity.Id, components);

        // An entity replicated here ran its create handlers where it was created
        if (local)
            handlers.RunCreateHandlers(new EntityHandle(entity, api));
    }

    private void OnDeleting(RawEntity entity) => handlers.Deleting(new EntityHandle(entity, api));
}
