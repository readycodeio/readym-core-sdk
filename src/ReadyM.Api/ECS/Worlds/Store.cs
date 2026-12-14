using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Components;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Generators;
using ReadyM.Api.Idents;
using ReadyM.Native.LowLevel;

namespace ReadyM.Api.ECS.Worlds;

[WrapperFor(typeof(EntityStore))]
[WrapperInclude("^Query.*")]
[WrapperInclude("^Count$")]
[WrapperInclude("^GetCommandBuffer$")] // TODO: Wrap to disable entity creation
[WrapperInclude("^GetEntityBy.*")]
[WrapperInclude("^TryGetEntityById$")]
[WrapperInclude("^OnEntit.*")] // TODO: Events expose underlying EntityStore
[WrapperInclude("^OnTag.*")]
[WrapperInclude("^EventRecorder")]
[WrapperInclude("^GetEntity.*")]
internal sealed partial class Store : IArchetypeRegistry, IArchetypeNames
{
    private struct ArchetypeEntry
    {
        public ArchetypeBuilder Builder;
        public Action<CreateEntityBatch> Constructor;
        public Action<Entity>? PostCreateInit;
    }

    private class CreateEntityBatchCallback : IArchetypeBuilderCallback
    {
        public CreateEntityBatch? Batch;

        public void AcceptComponentType<T>(ArchetypeBuilder builder)
            where T : struct, IComponent
            => Batch!.Add<T>();

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue)
            where T : struct, IComponent
            => Batch!.Add<T>(defaultValue);

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
            => Batch!.Add(structIndex, stride);

        public void AcceptTag<T>(ArchetypeBuilder builder)
            where T : struct, ITag
            => Batch!.AddTag<T>();

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
            => Batch!.AddTags(tags);
    }

    private class NativeInitCallback : IArchetypeBuilderCallback
    {
        public Action<Entity>? PostCreateInit;

        public void AcceptComponentType<T>(ArchetypeBuilder builder)
            where T : struct, IComponent
        {
            if (!typeof(INativeInit).IsAssignableFrom(typeof(T)))
            {
                return;
            }

            // Dispatched through the interface rather than a reflected delegate. Nothing calls Init
            // directly, so a trimmed or AOT build found no method and native init was skipped with only
            // a warning, leaving NativeList fields unallocated. An interface call is a static
            // reference, so every implementation stays rooted with no trimming descriptor to maintain.
            if (default(T) is not INativeInit)
            {
                throw new InvalidOperationException(
                    $"Component {typeof(T)} implements {nameof(INativeInit)} but cannot be dispatched to it, "
                    + "so its native fields would never be allocated.");
            }

            PostCreateInit = (Action<Entity>?)Delegate.Combine(PostCreateInit, new Action<Entity>(e =>
            {
                ref var comp = ref e.GetComponent<T>();

                // Boxed, so Init mutates the box, then copied back into the store.
                var init = (INativeInit)comp;
                init.Init(AllocatorKind.Default);
                comp = (T)init;
            }));
        }

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue)
            where T : struct, IComponent
            => AcceptComponentType<T>(builder);

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
        {
            // empty
        }

        public void AcceptTag<T>(ArchetypeBuilder builder)
            where T : struct, ITag
        {
            // empty
        }

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
        {
            // empty
        }
    }

    private readonly ILogger _logger;

    /// <summary>
    /// Runs native init for components the managed mod side owns. Those are registered here as opaque stride components, so
    /// <see cref="NativeInitCallback"/> cannot see them and the mod side has to do it. Null when no managed mod side is
    /// attached, which is always the case on the client.
    /// </summary>
    private Action<ArchetypeId, RawEntity, bool>? _modPostCreateInit;

    /// <summary>
    /// Tells the managed mod side an entity is about to be deleted, so that [DeleteHandler]s can run. Null on the client.
    /// </summary>
    private Action<RawEntity>? _modEntityDeletedCallback;

    private Thread? _thread;
    private int _nextArchetypeId;
    private readonly Dictionary<ArchetypeId, ArchetypeEntry> _archetypeEntries = [];
    private readonly Dictionary<int, ArchetypeId> _archetypeByEntityId = [];
    private readonly Dictionary<string, ArchetypeId> _archetypeIdByName = new(StringComparer.Ordinal);
    private readonly Dictionary<ArchetypeId, string> _archetypeNameById = [];
    private readonly CreateEntityBatchCallback _consCallback;
    private readonly NativeInitCallback _nativeInitCallback;
    private readonly List<IArchetypeBuilderCallback> _filters = [new SavedArchetypeFilter()];

    public SystemRoot SystemRoot { get; }

    // TODO: ArchetypeIds are positional (RegisterArchetype hands out _nextArchetypeId++) and travel on the
    // wire, so both sides must allocate the same archetypes in the same order. The registrations below hold
    // up: they reach DI before any mod Init and DryIoc enumerates in registration order, so each side takes
    // the core archetypes first and its game-specific ones next. What mods allocate afterwards does not: it
    // comes from the same counter, and the two sides load different mod sets, so a server-only mod's
    // archetypes sit on ids the client will hand to something else. Nothing checks this at connect. Needs
    // name-derived ids, or a per-side id space plus a handshake.
    /// <summary>How many entities the store holds.</summary>
    public int EntityCount => _wrapped.Count;

    public Store(EntityStore wrapped, ILogger logger, IEnumerable<IArchetypeRegistration> registrations)
    {
        _wrapped = wrapped;
        _logger = logger;
        _consCallback = new CreateEntityBatchCallback();
        _nativeInitCallback = new NativeInitCallback();

        SystemRoot = new SystemRoot();
        SystemRoot.AddStore(wrapped);
#if DEBUG
        SystemRoot.SetMonitorPerf(true);
#endif

        foreach (var registration in registrations)
        {
            registration.Register(this);
        }

        OnEntityDelete += ev =>
        {
            AssertThreadId();
            _modEntityDeletedCallback?.Invoke(ev.Entity.RawEntity);
        };
    }

    public void SetThread(Thread newThread)
    {
        _thread = newThread;
    }

    /// <summary>Whether the caller is on the thread the world runs on, the one its host marked with <see cref="SetThread"/>.</summary>
    internal bool IsOnOwnThread => Thread.CurrentThread == _thread;

    private void AssertThreadId()
    {
        if (!IsOnOwnThread)
        {
            throw new InvalidOperationException("Store can only be accessed from the thread it was created on.");
        }
    }

    private Action<CreateEntityBatch> CreateConstructor(ArchetypeBuilder builder)
    {
        return b =>
        {
            try
            {
                _consCallback.Batch = b;
                builder.Accept(_consCallback);
            }
            finally
            {
                _consCallback.Batch = null;
            }
        };
    }

    private Action<Entity>? CreatePostCreateInit(ArchetypeBuilder builder)
    {
        try
        {
            _nativeInitCallback.PostCreateInit = null;
            builder.Accept(_nativeInitCallback);
            var result = _nativeInitCallback.PostCreateInit;
            return result;
        }
        finally
        {
            _nativeInitCallback.PostCreateInit = null;
        }
    }

    public ArchetypeId RegisterArchetype(string name, ArchetypeBuilder builder)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("An archetype name must not be empty.", nameof(name));

        if (_archetypeIdByName.TryGetValue(name, out var existing))
            throw new InvalidOperationException($"Archetype name '{name}' is already registered as {existing}.");

        var archetypeId = RegisterArchetypeCore(builder);
        _archetypeIdByName.Add(name, archetypeId);
        _archetypeNameById.Add(archetypeId, name);

        _logger.LogDebug("Named archetype {ArchetypeId} '{Name}'", archetypeId, name);

        return archetypeId;
    }

    [Obsolete("Name the archetype with RegisterArchetype(name, builder). Unnamed archetypes are never persisted.")]
    public ArchetypeId RegisterArchetype(ArchetypeBuilder builder)
        => RegisterArchetypeCore(builder);

    public bool TryGetArchetypeId(string name, out ArchetypeId archetypeId)
        => _archetypeIdByName.TryGetValue(name, out archetypeId);

    public bool TryGetName(ArchetypeId archetypeId, [NotNullWhen(true)] out string? name)
        => _archetypeNameById.TryGetValue(archetypeId, out name);

    private ArchetypeId RegisterArchetypeCore(ArchetypeBuilder builder)
    {
        // An archetype's id is one byte
        if (_nextArchetypeId > byte.MaxValue)
            throw new InvalidOperationException($"Cannot register more than {byte.MaxValue + 1} archetypes.");

        var archetypeId = new ArchetypeId((byte)_nextArchetypeId++);
        var cons = CreateConstructor(builder);
        var postCreateInit = CreatePostCreateInit(builder);

        foreach (var filter in _filters)
        {
            builder.RegisterFilter(filter);
        }

        _archetypeEntries[archetypeId] = new ArchetypeEntry
        {
            Builder = builder,
            Constructor = cons,
            PostCreateInit = postCreateInit,
        };

        _logger.LogDebug("Registering archetype {ArchetypeId} {Builder}", archetypeId, builder);

        return archetypeId;
    }

    public void ModifyArchetype(ArchetypeId archetypeId, Action<ArchetypeBuilder> callback)
    {
        if (!_archetypeEntries.TryGetValue(archetypeId, out var entry))
        {
            throw new ArgumentException($"Archetype with ID {archetypeId} is not registered.");
        }

        _logger.LogDebug("Modifying archetype {ArchetypeId} {Target}:{Method}", archetypeId, entry.Builder, callback.Method);

        callback(entry.Builder);
        entry.Constructor = CreateConstructor(entry.Builder);
        entry.PostCreateInit = CreatePostCreateInit(entry.Builder);
        _archetypeEntries[archetypeId] = entry;
    }

    /// <summary>
    /// Registers the managed mod side's native init hook. Called once while the managed mod side initializes.
    /// </summary>
    public void SetModPostCreateInit(Action<ArchetypeId, RawEntity, bool>? callback)
        => _modPostCreateInit = callback;

    /// <summary>
    /// Registers the managed mod side's delete hook. Called once while the managed mod side initializes.
    /// </summary>
    public void SetModEntityDeletedCallback(Action<RawEntity>? callback) => _modEntityDeletedCallback = callback;

    /// <param name="local">False for an entity that was created elsewhere and is arriving here.</param>
    internal Entity CreateEntity(
        ArchetypeId archetypeId,
        Action<EntityBuilder>? setComponents = null,
        bool local = true)
    {
        AssertThreadId();

        if (!_archetypeEntries.TryGetValue(archetypeId, out var entry))
        {
            throw new ArgumentException($"Archetype with ID {archetypeId} is not registered.");
        }

        var batch = _wrapped.Batch();
        var builder = new EntityBuilder(batch);
        entry.Constructor.Invoke(batch);
        setComponents?.Invoke(builder);
        var entity = batch.CreateEntity();
        entry.PostCreateInit?.Invoke(entity);

        // Mod components are stride components here, so their init has to happen on the mod side. This runs before
        // anything can observe the entity, which matters for remote entities: the containers must exist before a
        // snapshot or delta is applied into them.
        _modPostCreateInit?.Invoke(archetypeId, entity.RawEntity, local);

        _archetypeByEntityId[entity.Id] = archetypeId;

        return entity;
    }

    public bool IsReplicated(ArchetypeId archetypeId)
    {
        if (!_archetypeEntries.TryGetValue(archetypeId, out var entry))
        {
            throw new ArgumentException($"Archetype with ID {archetypeId} is not registered.");
        }

        return entry.Builder.IsReplicated;
    }

    /// <summary>
    /// The archetype an entity was created under.
    /// </summary>
    internal bool TryGetArchetypeId(Entity entity, out ArchetypeId archetypeId)
        => _archetypeByEntityId.TryGetValue(entity.Id, out archetypeId);

    /// <summary>
    /// Returns the index for indexed components to search entities with a specific component value in O(1).<br/>
    /// Executes in O(1).
    /// </summary>
    public ComponentIndex<TIndexedComponent, TValue> ComponentIndex<TIndexedComponent, TValue>()
        where TIndexedComponent : struct, IIndexedComponent<TValue>
    {
        return _wrapped.ComponentIndex<TIndexedComponent, TValue>();
    }

    /// <summary>
    /// Returns the index for link components to search entities with a specific entity in O(1).<br/>
    /// Executes in O(1).
    /// </summary>
    public LinkComponentIndex<TLinkComponent> LinkComponentIndex<TLinkComponent>()
        where TLinkComponent : struct, ILinkComponent
    {
        return _wrapped.LinkComponentIndex<TLinkComponent>();
    }

    public void RegisterFilter(IArchetypeBuilderCallback filter)
    {
        _filters.Add(filter);

        foreach (var entry in _archetypeEntries.Values)
        {
            entry.Builder.RegisterFilter(filter);
        }
    }

    internal void ForceAOT<T>()
        where T : struct, IComponent
    {
        default(NativeInitCallback)!.AcceptComponentType<T>(null!);
        // ReSharper disable once SuspiciousTypeConversion.Global
        if (default(T) is INativeInit nativeInit)
            nativeInit.Init(default);
    }
}