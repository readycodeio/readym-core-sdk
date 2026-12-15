using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Idents;
using ReadyM.Api.Mapping.Data;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Ecs;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// The v1 server entity api a mod reaches the relay's entities through.
/// <para>
/// Thread affinity: used from the mod API's thread, the init thread until the relay loop starts and then the world
/// thread.
/// </para>
/// </summary>
internal sealed class ServerEntityApi : IEntityApi, IChunkSource
{
    // --- [OWNED] the init thread until the relay loop starts, then the world thread ----------------------------------
    // NO LOCK: the relay loop's thread starts after initialization ends, so one thread at a time touches these.
    private readonly QueryDelegate _query;
    private readonly GetComponentSlotDelegate _getComponentSlot;
    private readonly SetComponentDelegate _setComponent;
    private readonly FindByIndexDelegate _findByIndex;
    private readonly QueryInScopeDelegate _queryInScope;
    private readonly QueryInDimensionDelegate _queryInDimension;
    private readonly TryGetEntityScopeDelegate _tryGetEntityScope;
    private readonly IsEntityAliveDelegate _isEntityAlive;
    private readonly IsOnWorldThreadDelegate _isOnWorldThread;
    private readonly CreateLocalEntityDelegate _createLocalEntity;
    private readonly CreateLocalEntityInScopeDelegate _createLocalEntityInScope;
    private readonly CreateNetworkedEntityDelegate _createNetworkedEntity;
    private readonly CreateNetworkedEntityInScopeDelegate _createNetworkedEntityInScope;
    private readonly DeleteNetworkedEntityDelegate _deleteEntity;
    private readonly RegisterArchetypeDelegate _registerArchetype;
    private readonly ResolveArchetypeDelegate _resolveArchetype;
    private readonly AddArchetypeTagDelegate? _addArchetypeTag;
    private readonly MakeResidentDelegate? _makeResident;
    private readonly EndResidencyDelegate? _endResidency;
    private readonly IsResidentDelegate? _isResident;
    private readonly MakeResidentOfCellDelegate? _makeResidentOfCell;
    // FixMe(2026-10-18-twins-archetypes): each set's archetype id is resolved or registered on the host on first use, after Store
    // sealed, and cached here. The shapes' archetypes become registrations Store receives before it seals, and a holder
    // built from the sealed Store gives their ids.
    private readonly Dictionary<ComponentSet, ArchetypeId> _archetypeIds = new();
    private readonly ModAllComponentRegistry _registry;
    private readonly Dictionary<ComponentSet, int[]> _componentIds = new();
    private readonly ComponentIndexes _indexes = new();

    private readonly DimensionApi _dimensions;
    private QueryScope _scope = new();
    // --- END [OWNED] -------------------------------------------------------------------------------------------------

    /// <summary>Whether the caller is on the thread the host runs the world on.</summary>
    internal bool IsOnWorldThread => _isOnWorldThread() != 0;

    /// <param name="dimensions">Asked for the dimension an entity is in.</param>
    public ServerEntityApi(
        EcsApiPointers pointers,
        ArchetypePointers archetypes,
        ModAllComponentRegistry registry,
        DimensionApi dimensions)
    {
        _registry = registry;
        _dimensions = dimensions;
        _query = Marshal.GetDelegateForFunctionPointer<QueryDelegate>(pointers.Query);
        _getComponentSlot = Marshal.GetDelegateForFunctionPointer<GetComponentSlotDelegate>(pointers.GetComponentSlot);
        _setComponent = Marshal.GetDelegateForFunctionPointer<SetComponentDelegate>(pointers.SetComponent);
        _findByIndex = Marshal.GetDelegateForFunctionPointer<FindByIndexDelegate>(pointers.FindByIndex);
        _queryInScope = Marshal.GetDelegateForFunctionPointer<QueryInScopeDelegate>(pointers.QueryInScope);
        _queryInDimension = Marshal.GetDelegateForFunctionPointer<QueryInDimensionDelegate>(pointers.QueryInDimension);
        _tryGetEntityScope = Marshal.GetDelegateForFunctionPointer<TryGetEntityScopeDelegate>(pointers.TryGetEntityScope);
        _isEntityAlive = Marshal.GetDelegateForFunctionPointer<IsEntityAliveDelegate>(pointers.IsEntityAlive);
        _isOnWorldThread = Marshal.GetDelegateForFunctionPointer<IsOnWorldThreadDelegate>(pointers.IsOnWorldThread);
        _createLocalEntity = Marshal.GetDelegateForFunctionPointer<CreateLocalEntityDelegate>(pointers.CreateLocalEntity);
        _createLocalEntityInScope = Marshal.GetDelegateForFunctionPointer<CreateLocalEntityInScopeDelegate>(pointers.CreateLocalEntityInScope);
        _createNetworkedEntity = Marshal.GetDelegateForFunctionPointer<CreateNetworkedEntityDelegate>(pointers.CreateNetworkedEntity);
        _createNetworkedEntityInScope = Marshal.GetDelegateForFunctionPointer<CreateNetworkedEntityInScopeDelegate>(pointers.CreateNetworkedEntityInScope);
        _deleteEntity = Marshal.GetDelegateForFunctionPointer<DeleteNetworkedEntityDelegate>(pointers.DeleteNetworkedEntity);
        _registerArchetype = Marshal.GetDelegateForFunctionPointer<RegisterArchetypeDelegate>(archetypes.RegisterArchetype);
        _resolveArchetype = Marshal.GetDelegateForFunctionPointer<ResolveArchetypeDelegate>(archetypes.ResolveArchetype);
        _addArchetypeTag = archetypes.AddArchetypeTag == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<AddArchetypeTagDelegate>(archetypes.AddArchetypeTag);
        _makeResident = pointers.MakeResident == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<MakeResidentDelegate>(pointers.MakeResident);
        _endResidency = pointers.EndResidency == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<EndResidencyDelegate>(pointers.EndResidency);
        _isResident = pointers.IsResident == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<IsResidentDelegate>(pointers.IsResident);
        _makeResidentOfCell = pointers.MakeResidentOfCell == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<MakeResidentOfCellDelegate>(pointers.MakeResidentOfCell);
    }

    public void MakeResident(RawEntity rawEntity, FullCellId cellId)
    {
        if (_makeResidentOfCell is null)
            throw new NotSupportedException("This server keeps no residents.");

        if (_makeResidentOfCell(rawEntity, cellId) == 0)
            throw new InvalidOperationException($"Entity {rawEntity.Id} is in a scope or is a resident already. Only an entity in no scope can be made a resident of a named cell.");
    }

    public void MakeResident(RawEntity rawEntity)
    {
        if (_makeResident is null)
            throw new NotSupportedException("This server keeps no residents.");

        if (_makeResident(rawEntity) == 0)
            throw new InvalidOperationException($"Entity {rawEntity.Id} is not in a cell. Only an entity in a cell can become a resident.");
    }

    public void EndResidency(RawEntity rawEntity)
    {
        if (_endResidency is null)
            throw new NotSupportedException("This server keeps no residents.");

        if (_endResidency(rawEntity) == 0)
            throw new InvalidOperationException($"Entity {rawEntity.Id} is not a resident standing in a cell. Its cell has to be in memory to take it back.");
    }

    public bool IsResident(RawEntity rawEntity)
        => _isResident is not null && _isResident(rawEntity) != 0;

    /// <summary>Whether the entity is networked is what its archetype declared, whatever components it holds.</summary>
    /// <param name="owner">Null leaves it the server's.</param>
    public RawEntity Create(ComponentSet components, RawEntity? scope = null, PlayerId? owner = null)
    {
        _scope.RefuseIfInQuery("Creating an entity");

        var archetype = ArchetypeOf(components);
        var named = owner.HasValue ? (byte)1 : (byte)0;

        var created = scope switch
        {
            { } holder when components.Replicated
                => _createNetworkedEntityInScope(archetype, holder, named, owner ?? default),
            { } holder => _createLocalEntityInScope(archetype, holder),
            _ when components.Replicated => _createNetworkedEntity(archetype, named, owner ?? default),
            _ => _createLocalEntity(archetype)
        };

        // Only a scoped create can come back empty, and that is the scope having gone.
        if (scope is { } asked && created.Id == 0)
            throw new InvalidEntityException($"Scope {asked.Id} is gone.");

        return Created(created, components);
    }

    // FixMe(2026-10-18-twins-archetypes): resolves, registers and tags a set's archetype on first use, after Store sealed. It reads
    // the id from a holder built from the sealed Store instead.
    private ArchetypeId ArchetypeOf(ComponentSet components)
    {
        if (_archetypeIds.TryGetValue(components, out var id))
            return id;

        id = Tagged(components, Bound(components) ?? Local(components));
        _archetypeIds.Add(components, id);
        return id;
    }

    /// <summary>
    /// Registers an archetype under its full name for every replicated shape the game does not bind. A client
    /// does the same with the shapes it loads, so the two agree on the ids as long as they load the same ones.
    /// </summary>
    // FixMe(2026-10-18-twins-archetypes): registers the replicated shapes on the host after Store sealed, so they take the next
    // ids in the order they load. They become registrations Store receives before it seals.
    internal int RegisterReplicatedShapes()
    {
        var registered = 0;

        foreach (var (shape, name, components) in ArchetypeContributions.Replicated())
        {
            if (Binds(shape))
                continue;

            Register(components, new NativeString256(name, useWide: false));
            registered++;
        }

        return registered;
    }

    /// <summary>
    /// Settles the archetype of every shape that declared tags.
    /// </summary>
    // FixMe(2026-10-18-twins-archetypes): tags the shapes' archetypes on the host after Store sealed. The tags become part of
    // the registrations Store receives before it seals.
    internal int ApplyDeclaredTags()
    {
        var applied = 0;

        foreach (var shape in ArchetypeRegistry.TaggedShapes())
        {
            if (Activator.CreateInstance(shape) is not IArchetypeQueryable queryable)
                continue;

            var components = ArchetypeRegistry.SetFor(shape, queryable.Components);

            if (components.Replicated && !Binds(shape))
                continue;

            ArchetypeOf(components);
            applied++;
        }

        return applied;
    }

    /// <summary>Whether this game registers an archetype for the shape.</summary>
    private bool Binds(Type shape)
        => shape.FullName is { } name && _resolveArchetype(new NativeString256(name, useWide: false)) >= 0;

    /// <summary>Puts the shape's [Tag]s on the archetype, once, as it is first resolved.</summary>
    // FixMe(2026-10-18-twins-archetypes): adds a shape's tags to its archetype after Store sealed. The tags become part of its
    // registration.
    private ArchetypeId Tagged(ComponentSet components, ArchetypeId archetype)
    {
        if (_addArchetypeTag is null
            || ArchetypeRegistry.ShapeOf(components) is not { } shape)
            return archetype;

        foreach (var tag in ArchetypeRegistry.TagsFor(shape))
        {
            if (tag.FullName is not { } name)
                continue;

            if (_addArchetypeTag(archetype, new NativeString256(name, useWide: false)) == 0)
                throw new InvalidOperationException(
                    $"{shape.FullName} asks for the tag {name}, which this game's ECS does not know. A tag "
                    + "reaches the schema by being registered with the rest of them before the mods load.");
        }

        return archetype;
    }

    /// <summary>The archetype registered under the shape's name, or null when there is none.</summary>
    // FixMe(2026-10-18-twins-archetypes): resolves the shape's archetype by name through a pointer on first use. A holder built
    // from the sealed Store gives the id.
    private ArchetypeId? Bound(ComponentSet components)
    {
        if (ArchetypeRegistry.ShapeOf(components)?.FullName is not { } shape)
            return null;

        var id = _resolveArchetype(new NativeString256(shape, useWide: false));

        if (id > byte.MaxValue)
            throw new InvalidOperationException(
                $"The relay gave {shape} the archetype id {id}, and an archetype's id is one byte.");

        return id >= 0 ? new ArchetypeId((byte)id) : null;
    }

    /// <summary>A fresh archetype for a set that never leaves this side.</summary>
    // FixMe(2026-10-18-twins-archetypes): registers an unnamed archetype on first use, after Store sealed. Local shapes become
    // named registrations Store receives before it seals.
    private ArchetypeId Local(ComponentSet components)
    {
        // Registered now, its id would depend on what this side happened to create first, and the client would
        // read the entity as whatever it gave that id to.
        if (components.Replicated)
            throw new InvalidOperationException(
                $"{ArchetypeRegistry.ShapeOf(components)?.FullName ?? components.ToString()} replicates, but "
                + "no archetype was registered for it. The SDK registers one for every replicated shape loaded "
                + "by the time the mods start. An archetype that never leaves this side is "
                + "[Archetype(Networked = false)].");

        // Unnamed: a local shape declares no stable name yet, so its entities are not persisted.
        return Register(components, NativeString256.Null);
    }

    // A component holding a native collection has no memory until this runs, so it happens as the
    // entity is created rather than being left to whoever writes the shape first. What a shape asked
    // to run follows, once the entity is whole.
    private RawEntity Created(RawEntity rawEntity, ComponentSet components)
    {
        var handle = new EntityHandle(rawEntity, this);

        if (NativeInitRegistry.Any)
            NativeInitRegistry.InitAll(handle, components);

        if (CreateHandlerRegistry.Any)
            CreateHandlerRegistry.RunAll(handle);

        return rawEntity;
    }


    public bool Delete(RawEntity rawEntity)
    {
        if (!IsAlive(rawEntity))
            return false;

        if (_scope.InQuery)
            return _scope.Mark(rawEntity);

        return _deleteEntity(rawEntity, MatchRevision) != 0;
    }

    public void EnterQuery() => _scope.Enter();

    public void LeaveQuery()
    {
        if (!_scope.Leave())
            return;

        _scope.BeginDrain();

        foreach (var rawEntity in _scope.Pending)
            _deleteEntity(rawEntity, MatchRevision);

        _scope.Clear();
    }

    // FixMe(2026-10-18-twins-archetypes): registers an archetype on the host through a pointer after Store sealed and takes the
    // id it hands back. It becomes a registration Store receives before it seals.
    private ArchetypeId Register(ComponentSet components, NativeString256 name)
    {
        var ids = new List<int>(ResolveIds(components));

        foreach (var component in components.Types)
        {
            if (ChangeComponents.Of(component) is { } change && _registry.TryGetComponentId(change, out var changeId) && !ids.Contains(changeId))
                ids.Add(changeId);
        }

        var native = new NativeList<int>(ids.Count, AllocatorKind.Default);

        foreach (var id in ids)
            native.Add(id);

        return _registerArchetype(name, native);
    }

    public unsafe bool TryGetScope(RawEntity entity, out RawEntity scope)
    {
        RawEntity found;

        if (_tryGetEntityScope(entity, &found) == 0)
        {
            scope = default;
            return false;
        }

        scope = found;
        return true;
    }

    public unsafe EntityBuffer CollectInScope(RawEntity scope, ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = EntityBuffer.Rent();

        var previous = _collecting;
        _collecting = buffer;

        try
        {
            fixed (int* componentIds = ids)
            {
                _queryInScope(componentIds, ids.Length, scope, CollectEntities);
            }
        }
        finally
        {
            _collecting = previous;
        }

        return buffer;
    }

    /// <summary>What a scoped query walks: the dimension's entities when it names one, else the scope's.</summary>
    internal EntityBuffer CollectScoped(Scope scope, DimensionId? dimension, ComponentSet components)
        => dimension is { } inDimension
            ? CollectInDimension(inDimension, components)
            : CollectInScope(scope.Handle.RawEntity, components);

    /// <summary>The entities of a dimension that carry the components, walked down the host's scope tree.</summary>
    private unsafe EntityBuffer CollectInDimension(DimensionId dimension, ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = EntityBuffer.Rent();

        var previous = _collecting;
        _collecting = buffer;

        try
        {
            fixed (int* componentIds = ids)
            {
                _queryInDimension(componentIds, ids.Length, dimension, CollectEntities);
            }
        }
        finally
        {
            _collecting = previous;
        }

        return buffer;
    }

    private static readonly unsafe EntityListCallback CollectEntities = static (entities, count) =>
    {
        if (count > 0)
            new ReadOnlySpan<RawEntity>((void*)entities, count).CopyTo(_collecting!.Reserve(count));
    };

    public bool IsAlive(RawEntity rawEntity)
        => !_scope.IsPending(rawEntity) && _isEntityAlive(rawEntity, MatchRevision) != 0;

    public unsafe bool HasComponents(RawEntity rawEntity, ComponentSet components)
    {
        if (!IsAlive(rawEntity))
            throw new InvalidEntityException($"Entity {rawEntity.Id} is gone.");

        if (components.Types.Length == 0)
            return true;

        foreach (var componentId in ResolveIds(components))
        {
            ComponentSlot slot;
            _getComponentSlot(rawEntity, MatchRevision, componentId, &slot);

            if (!slot.Found())
                return false;
        }

        return true;
    }

    public bool Allows(RawEntity rawEntity, Type component, WriteKind kind) => true;

    public bool ShouldApplyToGame(RawEntity rawEntity, Type component) => false;

    public bool Mirrors<TComponent, TValue>(
        RawEntity rawEntity,
        in TComponent component,
        Field<TComponent, TValue> field
    ) where TComponent : struct, IComponent
        => true;

    public bool Write<TComponent, TValue>(
        RawEntity rawEntity,
        ref TComponent component,
        Field<TComponent, TValue> field,
        TValue value,
        WriteKind kind
    ) where TComponent : struct, IComponent
    {
        field.SetFromApi(ref component, value, rawEntity.Id);
        return true;
    }

    public void Predict<TComponent, TValue>(
        RawEntity rawEntity, Field<TComponent, TValue> field, TValue value, string member)
        where TComponent : struct, INetworkedComponent
        => throw new InvalidOperationException($"Only a client predicts. '{member}' was predicted on the server.");

    public int ComponentIdOf(Type type) => _registry.GetComponentId(type);

    public unsafe ComponentRef Locate(RawEntity rawEntity, int componentId)
    {
        if (_scope.IsPending(rawEntity))
            throw new InvalidEntityException($"Entity {rawEntity.Id} was deleted by the running query.");

        ComponentSlot slot;
        _getComponentSlot(rawEntity, MatchRevision, componentId, &slot);

        if (slot.HeapSelf != IntPtr.Zero)
            return new ComponentRef(((IComponentArray)GCHandle.FromIntPtr(slot.HeapSelf).Target!).Components, slot.Index);

        return slot.Data != IntPtr.Zero ? new ComponentRef(slot.Data) : default;
    }

    /// <summary>Writes the whole component and moves it in the index kept beside it.</summary>
    public unsafe void ReplaceIndexed<TComponent, TKey>(RawEntity rawEntity, TComponent component)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var id = _registry.GetComponentId<TComponent>();

        ComponentSlot slot;
        _getComponentSlot(rawEntity, MatchRevision, id, &slot);

        if (!slot.Found())
            throw Missing<TComponent>(rawEntity);

        if (slot.HeapSelf == IntPtr.Zero)
        {
            var copy = component;

            switch (_setComponent(rawEntity, MatchRevision, id, &copy, Unsafe.SizeOf<TComponent>()))
            {
                case IndexResult.NoIndex:
                    throw NoIndex<TComponent, TKey>();
                case IndexResult.Missed:
                    throw Missing<TComponent>(rawEntity);
            }

            return;
        }

        ref var stored = ref SlotRef<TComponent>(slot);

        _indexes.Forget<TComponent, TKey>(stored.GetIndexedValue(), rawEntity);

        stored = component;

        _indexes.Remember<TComponent, TKey>(component.GetIndexedValue(), rawEntity);
    }

    public unsafe bool TryFindByIndex<TComponent, TKey>(TKey key, out RawEntity entity)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var id = _registry.GetComponentId<TComponent>();

        if (_indexes.TryFind<TComponent, TKey>(key, out entity))
        {
            if (Holds<TComponent, TKey>(entity, id, key))
                return true;

            _indexes.Forget<TComponent, TKey>(key, entity);
        }

        RawEntity found;
        var copy = key;

        switch (_findByIndex(id, &copy, Unsafe.SizeOf<TKey>(), &found))
        {
            case IndexResult.Done:
                entity = found;
                return true;
            case IndexResult.NoIndex:
                throw NoIndex<TComponent, TKey>();
            case IndexResult.ModOwned:
                return TryFindByWalking<TComponent, TKey>(id, key, out entity);
            default:
                entity = default;
                return false;
        }
    }

    private bool TryFindByWalking<TComponent, TKey>(int id, TKey key, out RawEntity entity)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var carriers = CollectMatching(ComponentSet.Of<TComponent>());

        try
        {
            for (var i = 0; i < carriers.Count; i++)
            {
                if (!Holds<TComponent, TKey>(carriers[i], id, key))
                    continue;

                entity = carriers[i];

                // So the next lookup by the same key is answered without walking again.
                _indexes.Remember<TComponent, TKey>(key, entity);
                return true;
            }
        }
        finally
        {
            carriers.Return();
        }

        entity = default;
        return false;
    }

    /// <summary>The dimension an entity is in, as the host says.</summary>
    internal DimensionId DimensionOf(RawEntity entity) => _dimensions.EntityDimensionOf(entity);

    private bool Holds<TComponent, TKey>(RawEntity entity, int id, TKey key)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        if (!IsAlive(entity))
            return false;

        var located = Locate(entity, id);

        return located.Found
               && EqualityComparer<TKey>.Default.Equals(located.As<TComponent>().GetIndexedValue(), key);
    }

    private static InvalidOperationException NoIndex<TComponent, TKey>()
        => new($"This server keeps no index for {typeof(TComponent).Name}, so it cannot look one up by "
               + $"{typeof(TKey).Name}. The game registers it with RegisterIndexedComponent<{typeof(TComponent).Name}, "
               + $"{typeof(TKey).Name}>(); until then, find it with a query.");

    private static ref TComponent SlotRef<TComponent>(scoped in ComponentSlot slot) where TComponent : struct
    {
        var heap = (TypedComponentHeap<TComponent>)GCHandle.FromIntPtr(slot.HeapSelf).Target!;

        return ref heap.GetRef(slot.Index);
    }

    private static ComponentNotFoundException Missing<T>(RawEntity rawEntity)
        => new($"Entity {rawEntity.Id} does not carry {typeof(T).Name}.");

    internal unsafe EntityBuffer CollectMatching(ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = EntityBuffer.Rent();
        var previous = _collecting;
        _collecting = buffer;

        try
        {
            fixed (int* componentIds = ids)
            {
                _query(componentIds, ids.Length, Collect);
            }
        }
        finally
        {
            _collecting = previous;
        }

        return buffer;
    }

    EntityHandle IChunkSource.Prototype => new(default, this);

    unsafe ChunkBuffer IChunkSource.Collect(ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = ChunkBuffer.Rent(ids.Length);
        var previous = _collectingChunks;
        _collectingChunks = buffer;

        try
        {
            fixed (int* componentIds = ids)
            {
                _query(componentIds, ids.Length, CollectChunk);
            }
        }
        finally
        {
            _collectingChunks = previous;
        }

        return buffer;
    }

    // --- [SYNC] the buffer CollectChunk fills ------------------------------------------------------------------------
    /// PROTECTS:  _collectingChunks, the buffer the static callback below appends to.
    /// PRODUCER:  each query call on its caller's thread sets it, and restores the previous value when it returns.
    /// CONSUMER:  the static callback, which the relay calls back synchronously on that same thread.
    /// ATOMICITY: per thread ([ThreadStatic]): two ServerEntityApi instances on two threads (parallel test classes,
    ///            each with its own fake relay) never see each other's buffer.
    /// ORDER:     no lock is taken.
    [ThreadStatic]
    private static ChunkBuffer? _collectingChunks;
    // --- END [SYNC] the buffer CollectChunk fills --------------------------------------------------------------------

    private static readonly unsafe ChunkCallback CollectChunk = static (entities, comps, n, count) =>
    {
        var slots = _collectingChunks!.Append(entities, count);
        for (var i = 0; i < n; i++)
        {
            ref readonly var comp = ref comps[i];
            slots[i] = comp.HeapSelf != IntPtr.Zero
                ? new ChunkSlot(((IComponentArray)GCHandle.FromIntPtr(comp.HeapSelf).Target!).Components, comp.Stride)
                : new ChunkSlot(comp.Data, comp.Stride);
        }
    };


    private int[] ResolveIds(ComponentSet components)
    {
        if (_componentIds.TryGetValue(components, out var ids))
            return ids;

        if (components.Types.Length == 0)
            throw new NotSupportedException(
                "An archetype with no components cannot be queried on the server: its identity there is its component set.");

        ids = new int[components.Types.Length];

        for (var i = 0; i < ids.Length; i++)
            ids[i] = _registry.GetComponentId(components.Types[i]);

        _componentIds.Add(components, ids);
        return ids;
    }

    // A v1 handle always carries the revision it was created with, so every call opts into the
    // check. The relay reports an identity whose id now holds another entity as gone.
    private const byte MatchRevision = 1;

    // --- [SYNC] the buffer Collect fills ------------------------------------------------------------------------
    /// PROTECTS:  _collecting, the buffer the static callback below appends to.
    /// PRODUCER:  each query call on its caller's thread sets it, and restores the previous value when it returns.
    /// CONSUMER:  the static callback, which the relay calls back synchronously on that same thread.
    /// ATOMICITY: per thread ([ThreadStatic]): two ServerEntityApi instances on two threads (parallel test classes,
    ///            each with its own fake relay) never see each other's buffer.
    /// ORDER:     no lock is taken.
    [ThreadStatic]
    private static EntityBuffer? _collecting;
    // --- END [SYNC] the buffer Collect fills -------------------------------------------------------------------------

    private static readonly unsafe ChunkCallback Collect =
        static (entities, _, _, count) => new ReadOnlySpan<RawEntity>((void*)entities, count).CopyTo(_collecting!.Reserve(count));
}