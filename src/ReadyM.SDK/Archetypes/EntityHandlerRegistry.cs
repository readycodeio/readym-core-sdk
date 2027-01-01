using Microsoft.Extensions.Logging;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Archetypes;

/// <summary>One container's entity handlers and native inits, sealed by construction.</summary>
internal sealed class EntityHandlerRegistry
{
    private event Action<EntityHandle>? CreatedWatchers;
    private event Action<EntityHandle>? DeletedWatchers;

    internal Action Watch(bool created, Action<EntityHandle> callback)
    {
        if (created)
        {
            CreatedWatchers += callback;
            return () => CreatedWatchers -= callback;
        }

        DeletedWatchers += callback;
        return () => DeletedWatchers -= callback;
    }

    private readonly HandlerTable _created;
    private readonly HandlerTable _deleted;
    private readonly Dictionary<Type, NativeInitRegistration> _nativeInitOf = [];

    /// <exception cref="InvalidOperationException">A shape declares two create or two delete handlers of its own.</exception>
    public EntityHandlerRegistry(
        IEnumerable<CreateHandlerRegistration> created,
        IEnumerable<DeleteHandlerRegistration> deleted,
        IEnumerable<NativeInitRegistration> nativeInits,
        ILogger logger)
    {
        _created = new HandlerTable(created, logger);
        _deleted = new HandlerTable(deleted, logger);

        foreach (var init in nativeInits)
            _nativeInitOf[init.Component] = init;
    }

    /// <summary>Runs the native inits of the entity's components, then its create handlers.</summary>
    public void Created(in EntityHandle handle, ComponentSet components)
    {
        foreach (var component in components.Types)
            if (_nativeInitOf.TryGetValue(component, out var init))
                init.Init(handle);

        RunCreateHandlers(handle);
    }

    /// <summary>Runs every native init whose component the entity carries.</summary>
    public void InitNativeIfPresent(int entityId, IComponentsById components)
    {
        foreach (var init in _nativeInitOf.Values)
            init.InitIfPresent(entityId, components);
    }

    /// <summary>Runs the create handlers, the shape's own first, so a watcher reads what the shape set up for itself.</summary>
    public void RunCreateHandlers(in EntityHandle handle)
    {
        _created.Run(handle, shapeFirst: true);
        CreatedWatchers?.Invoke(handle);
    }

    /// <summary>Runs the delete handlers, the shape's own last.</summary>
    public void Deleting(in EntityHandle handle)
    {
        DeletedWatchers?.Invoke(handle);
        _deleted.Run(handle, shapeFirst: false);
    }
}
