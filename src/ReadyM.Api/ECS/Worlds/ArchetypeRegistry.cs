using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Components;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Idents;
using ReadyM.Api.Interop;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;

namespace ReadyM.Api.ECS.Worlds;

/// <summary>
/// Every archetype is a registration ArchetypeRegistry receives before it seals; which shape is a game's archetype is a
/// declared fact the seal processes, as it does filters.
/// </summary>
internal sealed unsafe partial class ArchetypeRegistry : IArchetypeRegistry, IArchetypeNames, IDisposable
{
    /// <summary>
    /// Both ways, as its managed twin's: CreateNativeBinding fills the two lookups, for the twin to call; Bind takes the
    /// twin's two raisers, for it to call.
    /// </summary>
    public struct NativeBinding
    {
        public IntPtr TryGetArchetypeId;     // TryGetArchetypeIdDelegate
        public IntPtr TryGetName;            // TryGetNameDelegate
        public IntPtr RaiseEntityCreated;    // PostCreateEntityInitDelegate
        public IntPtr RaiseEntityDeleting;   // EntityDeletedDelegate
    }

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

    private readonly EntityStore _world;

    private readonly ILogger _logger;

    // Pins the two lookups bind step 4b hands the managed twin; Dispose frees it
    private readonly PinnedDelegateStore _pinnedDelegates;

    // The managed twin's raisers, as function pointers since their delegate types live in an assembly above this one.
    // Null while unbound, as the client always is. Bind sets them before the ECS thread starts; only that thread calls them.
    private delegate* unmanaged[Cdecl]<RawEntity, byte, void> _raiseEntityCreated;
    private delegate* unmanaged[Cdecl]<RawEntity, void> _raiseEntityDeleting;

    private Thread? _thread;

    /// <summary>What the registrations registered, until <see cref="Seal"/>; null after it.</summary>
    private Dictionary<ArchetypeName, ArchetypeBuilder>? _registered = [];

    /// <summary>What the registrations modified, until <see cref="Seal"/>; null after it.</summary>
    private List<(ArchetypeName Name, Action<ArchetypeBuilder> Callback)>? _modifications = [];

    private bool IsSealed => _registered is null;

    private readonly Dictionary<ArchetypeId, ArchetypeEntry> _archetypeEntries = [];
    private readonly Dictionary<int, ArchetypeId> _archetypeByEntityId = [];
    private readonly Dictionary<ArchetypeName, ArchetypeId> _archetypeIdByName = [];
    private readonly Dictionary<ArchetypeId, ArchetypeName> _archetypeNameById = [];
    private readonly CreateEntityBatchCallback _consCallback;
    private readonly NativeInitCallback _nativeInitCallback;
    private readonly List<IArchetypeBuilderCallback> _filters = [new SavedArchetypeFilter()];

    public SystemRoot SystemRoot { get; }

    public event EntityCreatedHandler? EntityCreated;

    public event EntityDeletingHandler? EntityDeleting;

    /// <summary>The most component types a schema can hold: a set of them is 512 bits, and bit 0 is not a type.</summary>
    public const int MaxComponentTypes = Friflo.Engine.ECS.Utils.BitSet.MaxIndex;

    /// <summary>
    /// How many component types this process's schema holds, the engine's and the mods' together, of
    /// <see cref="MaxComponentTypes"/>. Fixed once the schema is created.
    /// </summary>
    public static int ComponentTypeCount => EntityStore.GetEntitySchema().Components.Length - 1;

    /// <summary>
    /// Records every registration, then seals as the constructor ends: before the seal archetypes have names, after it
    /// ids.
    /// </summary>
    /// <param name="bindings">Which shapes are the game's archetypes, merged into them at the seal.</param>
    public ArchetypeRegistry(EntityStore world, ILogger logger, IEnumerable<IArchetypeRegistration> registrations,
        IEnumerable<IArchetypeShapeBindings> bindings)
    {
        _world = world;
        _logger = logger;
        _consCallback = new CreateEntityBatchCallback();
        _nativeInitCallback = new NativeInitCallback();

        SystemRoot = new SystemRoot();
        SystemRoot.AddStore(world);
#if DEBUG
        SystemRoot.SetMonitorPerf(true);
#endif

        foreach (var registration in registrations)
        {
            registration.Register(this);
        }

        Seal(bindings);

        // After the seal, so a constructor that throws leaves nothing to dispose
        _pinnedDelegates = new PinnedDelegateStore(logger);

        world.OnEntityDelete += ev =>
        {
            AssertThreadId();

            if (_raiseEntityDeleting != null)
                _raiseEntityDeleting(ev.Entity.RawEntity);

            EntityDeleting?.Invoke(ev.Entity.RawEntity);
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
            throw new InvalidOperationException("ArchetypeRegistry can only be accessed from the thread it was created on.");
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

    /// <summary>Records the archetype; throws on an empty name, a name registered twice, or once sealed.</summary>
    public void RegisterArchetype(ArchetypeName name, ArchetypeBuilder builder)
    {
        var registered = _registered ?? throw SealedFor($"register the archetype '{name}'");
        RefuseEmpty(name);

        if (registered.ContainsKey(name))
            throw new InvalidOperationException($"An archetype named '{name}' is already registered.");

        registered.Add(name, builder);
    }

    /// <summary>Records the modification, which <see cref="Seal"/> applies; throws once sealed.</summary>
    public void ModifyArchetype(ArchetypeName name, Action<ArchetypeBuilder> callback)
        => (_modifications ?? throw SealedFor($"modify the archetype '{name}'")).Add((name, callback));

    public ArchetypeId GetArchetypeId(ArchetypeName name)
        => TryGetArchetypeId(name, out var archetypeId)
            ? archetypeId
            : throw new InvalidOperationException($"No archetype named '{name}' is registered.");

    public bool TryGetArchetypeId(ArchetypeName name, out ArchetypeId archetypeId)
    {
        if (!IsSealed)
            throw new InvalidOperationException(
                $"ArchetypeRegistry has not sealed yet, so the archetype '{name}' has no id: ids are handed out as its constructor "
                + "ends. Look it up once ArchetypeRegistry is built.");

        return _archetypeIdByName.TryGetValue(name, out archetypeId);
    }

    public bool TryGetName(ArchetypeId archetypeId, out ArchetypeName name)
        => _archetypeNameById.TryGetValue(archetypeId, out name);

    /// <summary>Bind step 4b's AOT end: pins the two Try lookups for the managed twin, a miss as 0.</summary>
    public NativeBinding CreateNativeBinding() => new()
    {
        TryGetArchetypeId = _pinnedDelegates.PinDelegate<TryGetArchetypeIdDelegate>((name, archetypeId) =>
        {
            var found = TryGetArchetypeId(new ArchetypeName(name.ToString()), out var id);
            *archetypeId = id;
            return found ? (byte)1 : (byte)0;
        }),
        TryGetName = _pinnedDelegates.PinDelegate<TryGetNameDelegate>((archetypeId, name) =>
        {
            if (!TryGetName(archetypeId, out var found))
                return 0;

            *name = new NativeString256(found.Value, false);
            return 1;
        }),
    };

    /// <summary>Bind step 4b, the other way: from here each entity event is raised on the managed twin too, once.</summary>
    public void Bind(NativeBinding binding)
    {
        _raiseEntityCreated = (delegate* unmanaged[Cdecl]<RawEntity, byte, void>)binding.RaiseEntityCreated;
        _raiseEntityDeleting = (delegate* unmanaged[Cdecl]<RawEntity, void>)binding.RaiseEntityDeleting;
    }

    public void Dispose() => _pinnedDelegates.Dispose();

    /// <summary>
    /// Hands out the ids once every registration is in, as IdComponentRegistryBase does for components: replicated
    /// archetypes first, then local ones, each by ordinal name. A client registers its relay's replicated archetypes,
    /// so both agree on those. A bound shape's declaration merges into the game's archetype (whose replicated flag
    /// stands), a modification of it lands there, and its name resolves to that id.
    /// </summary>
    private void Seal(IEnumerable<IArchetypeShapeBindings> bindings)
    {
        var registered = _registered!;

        var aliases = new Dictionary<ArchetypeName, ArchetypeName>();

        foreach (var binding in bindings)
        foreach (var (shape, archetype) in binding.Bindings)
        {
            if (!registered.TryGetValue(archetype, out var game))
                throw new InvalidOperationException(
                    $"The shape '{shape}' is bound to the archetype '{archetype}', but no archetype by that name is registered.");

            var name = new ArchetypeName(shape);

            if (aliases.TryGetValue(name, out var bound))
                throw new InvalidOperationException(
                    $"The shape '{shape}' is bound to both the archetype '{bound}' and the archetype '{archetype}'.");

            aliases.Add(name, archetype);

            if (registered.TryGetValue(name, out var declared))
            {
                declared.MergeInto(game);
                registered.Remove(name);
            }
        }

        foreach (var (name, callback) in _modifications!)
        {
            if (!registered.TryGetValue(aliases.TryGetValue(name, out var game) ? game : name, out var builder))
                throw new InvalidOperationException(
                    $"No archetype named '{name}' is registered, but {callback.Method} modifies it.");

            callback(builder);
        }

        // An archetype's id is one byte
        if (registered.Count > byte.MaxValue + 1)
            throw new InvalidOperationException(
                $"Cannot register more than {byte.MaxValue + 1} archetypes; {registered.Count} were registered.");

        var ordered = registered
            .OrderByDescending(archetype => archetype.Value.IsReplicated)
            .ThenBy(archetype => archetype.Key.Value, StringComparer.Ordinal);

        var nextArchetypeId = 0;

        foreach (var archetype in ordered)
            AddEntry(new ArchetypeId((byte)nextArchetypeId++), archetype.Key, archetype.Value);

        foreach (var alias in aliases)
            _archetypeIdByName[alias.Key] = _archetypeIdByName[alias.Value];

        _registered = null;
        _modifications = null;
    }

    /// <summary>Builds one archetype's entry under the id it is handed: constructor, post-create init, filters, both name maps.</summary>
    private void AddEntry(ArchetypeId archetypeId, ArchetypeName name, ArchetypeBuilder builder)
    {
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

        _archetypeIdByName.Add(name, archetypeId);
        _archetypeNameById.Add(archetypeId, name);

        _logger.LogDebug("Registering archetype {ArchetypeId} '{Name}' {Builder}", archetypeId, name, builder);
    }

    private static void RefuseEmpty(ArchetypeName name)
    {
        if (string.IsNullOrEmpty(name.Value))
            throw new ArgumentException("An archetype name must not be empty.", nameof(name));
    }

    private static InvalidOperationException SealedFor(string what)
        => new($"ArchetypeRegistry is sealed, so it cannot {what}: register through an IArchetypeRegistration ArchetypeRegistry receives.");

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

        var batch = _world.Batch();
        var builder = new EntityBuilder(batch);
        entry.Constructor.Invoke(batch);
        setComponents?.Invoke(builder);
        var entity = batch.CreateEntity();
        entry.PostCreateInit?.Invoke(entity);

        // Mod components are stride components here, so their init has to happen on the mod side. This runs before
        // anything can observe the entity, which matters for remote entities: the containers must exist before a
        // snapshot or delta is applied into them.
        if (_raiseEntityCreated != null)
            _raiseEntityCreated(entity.RawEntity, local ? (byte)1 : (byte)0);

        EntityCreated?.Invoke(entity.RawEntity, local);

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

    /// <summary>Records a filter every archetype gets as the registry seals; throws once sealed.</summary>
    public void RegisterFilter(IArchetypeBuilderCallback filter)
    {
        if (IsSealed)
            throw SealedFor($"add the filter {filter.GetType().Name}");

        _filters.Add(filter);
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