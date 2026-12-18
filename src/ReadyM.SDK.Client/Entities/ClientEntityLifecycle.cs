using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Client.Entities;

/// <summary>
/// Runs what shapes and services asked for as this client's entities come and go. Constructing it builds the registry and
/// every handler's dependencies; Start subscribes.
/// </summary>
internal sealed class ClientEntityLifecycle(ClientEntityApi api, EntityStore world, EntityHandlerRegistry handlers) : IDisposable
{
    private bool _started;
    private bool _disposed;

    /// <summary>Subscribes the handlers to the api's creates and the world's deletes; once.</summary>
    /// <exception cref="InvalidOperationException">It was started already.</exception>
    /// <exception cref="ObjectDisposedException">It was disposed.</exception>
    public void Start()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(ClientEntityLifecycle));

        if (_started)
            throw new InvalidOperationException("The client's entity lifecycle is started once.");

        _started = true;
        api.EntityCreated += OnCreated;
        world.OnEntityDelete += OnDeleting;
    }

    /// <summary>Unsubscribes both.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (!_started)
            return;

        api.EntityCreated -= OnCreated;
        world.OnEntityDelete -= OnDeleting;
    }

    private void OnCreated(EntityHandle handle, ComponentSet components) => handlers.Created(handle, components);

    private void OnDeleting(EntityDelete going) => handlers.Deleting(new EntityHandle(going.Entity.RawEntity, api));
}
