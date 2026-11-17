using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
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
using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;

namespace ReadyM.SDK.Server.Entities;

internal sealed class ServerEntityApi : IEntityApi, IChunkSource, IDimensionLookup
{
    /// <summary>
    /// The dimension an entity is in, asked of the host. Set once the dimension api exists; until then, and in a test
    /// host without one, every entity counts as the default dimension's.
    /// </summary>
    internal Func<RawEntity, DimensionId>? DimensionOf { get; set; }

    /// <summary>Where a refused lookup is reported; set by the mod host.</summary>
    internal ILogger? Logger { get; set; }

    private readonly QueryDelegate _query;
    private readonly GetComponentSlotDelegate _getComponentSlot;
    private readonly SetComponentDelegate _setComponent;
    private readonly FindByIndexDelegate _findByIndex;
    private readonly QueryInScopeDelegate _queryInScope;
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
    private readonly ConcurrentDictionary<ComponentSet, ArchetypeId> _archetypeIds = new();
    private readonly ModComponentIds _registry;
    private readonly ConcurrentDictionary<ComponentSet, int[]> _componentIds = new();
    private readonly ComponentIndexes _indexes = new();

    private readonly HashSet<Type> _warnedAmbiguous = [];
    private readonly Func<RawEntity, DimensionId> _dimensionOf;
    private QueryScope _scope = new();

    /// <summary>Whether the caller is on the thread the host runs the world on.</summary>
    internal bool IsOnWorldThread => _isOnWorldThread() != 0;

    public ServerEntityApi(EcsApiPointers pointers, ArchetypePointers archetypes, ModComponentIds registry)
    {
        _registry = registry;
        _dimensionOf = DimensionOfEntity;
        _query = Marshal.GetDelegateForFunctionPointer<QueryDelegate>(pointers.Query);
        _getComponentSlot = Marshal.GetDelegateForFunctionPointer<GetComponentSlotDelegate>(pointers.GetComponentSlot);
        _setComponent = Marshal.GetDelegateForFunctionPointer<SetComponentDelegate>(pointers.SetComponent);
        _findByIndex = Marshal.GetDelegateForFunctionPointer<FindByIndexDelegate>(pointers.FindByIndex);
        _queryInScope = Marshal.GetDelegateForFunctionPointer<QueryInScopeDelegate>(pointers.QueryInScope);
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

    private ArchetypeId ArchetypeOf(ComponentSet components)
        => _archetypeIds.GetOrAdd(components, static (set, self) => self.Tagged(set, self.Bound(set) ?? self.Local(set)), this);

    /// <summary>
    /// Registers an archetype under its full name for every replicated shape the game does not bind. A client
    /// does the same with the shapes it loads, so the two agree on the ids as long as they load the same ones.
    /// </summary>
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

    private ArchetypeId Register(ComponentSet components, NativeString256 name)
    {
        var ids = new List<int>(ResolveIds(components));

        foreach (var component in components.Types)
        {
            if (ChangeComponents.Of(component) is { } change && _registry.TryResolve(change, out var changeId) && !ids.Contains(changeId))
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

    public int ComponentIdOf(Type type) => _registry.Resolve(type);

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
        var id = _registry.Resolve<TComponent>();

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

    // The host's own lookups by an id that is unique across dimensions (a network id) see them all.
    public bool TryFindByIndex<TComponent, TKey>(TKey key, out RawEntity entity)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
        => TryFindByIndex<TComponent, TKey>(key, DimensionFilter.EveryDimension, unique: false, out entity);

    public unsafe bool TryFindByIndex<TComponent, TKey>(TKey key, DimensionFilter filter, bool unique, out RawEntity entity)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var id = _registry.Resolve<TComponent>();
        var choice = new HolderChoice<RawEntity>(filter, unique);

        if (ChooseRemembered<TComponent, TKey>(id, key, ref choice))
            return Answer<TComponent, TKey>(key, choice, out entity);

        RawEntity found;
        var copy = key;

        switch (_findByIndex(id, &copy, Unsafe.SizeOf<TKey>(), filter, unique ? (byte)1 : (byte)0, &found))
        {
            case IndexResult.Done:
                entity = found;
                return true;
            case IndexResult.NoIndex:
                throw NoIndex<TComponent, TKey>();
            case IndexResult.Ambiguous:
                entity = default;
                return RefuseAmbiguous<TComponent, TKey>(key);
            case IndexResult.ModOwned:
                ChooseByWalking<TComponent, TKey>(id, key, filter, ref choice);
                return Answer<TComponent, TKey>(key, choice, out entity);
            default:
                entity = default;
                return false;
        }
    }

    private bool Answer<TComponent, TKey>(TKey key, in HolderChoice<RawEntity> choice, out RawEntity entity)
    {
        entity = choice.Found && !choice.Ambiguous ? choice.Holder : default;
        return choice.Ambiguous ? RefuseAmbiguous<TComponent, TKey>(key) : choice.Found;
    }

    /// <summary>
    /// Offers the holders this runtime remembers, dropping any that no longer hold the key. Settled when one answered:
    /// a value written past the index is not remembered, so a unique lookup sees only what was written here.
    /// </summary>
    private bool ChooseRemembered<TComponent, TKey>(int id, TKey key, ref HolderChoice<RawEntity> choice)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var holders = _indexes.Holders<TComponent, TKey>(key);

        // Newest first, and backwards so forgetting one keeps the rest in place
        for (var i = holders.Count - 1; i >= 0; i--)
        {
            var holder = holders[i];

            if (!Holds<TComponent, TKey>(holder, id, key))
            {
                _indexes.Forget<TComponent, TKey>(key, holder);
                continue;
            }

            if (choice.Offer(holder, _dimensionOf))
                break;
        }

        return choice.Found;
    }

    /// <summary>
    /// Walks every carrier of the component in the filter's dimensions (the host cut the query to them); the holder
    /// chosen is remembered for the next lookup.
    /// </summary>
    private void ChooseByWalking<TComponent, TKey>(int id, TKey key, DimensionFilter filter, ref HolderChoice<RawEntity> choice)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var carriers = CollectMatching(ComponentSet.Of<TComponent>(), filter);
        var walked = new HolderChoice<RawEntity>(DimensionFilter.EveryDimension, choice.IsUnique);

        try
        {
            for (var i = 0; i < carriers.Count; i++)
            {
                if (Holds<TComponent, TKey>(carriers[i], id, key) && walked.Offer(carriers[i], _dimensionOf))
                    break;
            }
        }
        finally
        {
            carriers.Return();
        }

        if (walked.Found && !walked.Ambiguous)
            _indexes.Remember<TComponent, TKey>(key, walked.Holder);

        choice = walked;
    }

    private DimensionId DimensionOfEntity(RawEntity entity) => DimensionOf?.Invoke(entity) ?? DimensionId.Default;

    // Once per component: a tick that keeps asking would otherwise fill the log
    private bool RefuseAmbiguous<TComponent, TKey>(TKey key)
    {
        if (_warnedAmbiguous.Add(typeof(TComponent)))
        {
            Logger?.LogWarning(
                "{Component} {Key} is held in more than one dimension; look it up with its dimension. Reported once per component",
                typeof(TComponent).Name, key);
        }

        return false;
    }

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

    internal unsafe EntityBuffer CollectMatching(ComponentSet components, DimensionFilter filter)
    {
        var ids = ResolveIds(components);
        var buffer = EntityBuffer.Rent();
        var previous = _collecting;
        _collecting = buffer;

        try
        {
            fixed (int* componentIds = ids)
            {
                _query(componentIds, ids.Length, filter, Collect);
            }
        }
        finally
        {
            _collecting = previous;
        }

        return buffer;
    }

    EntityHandle IChunkSource.Prototype => new(default, this);

    unsafe ChunkBuffer IChunkSource.Collect(ComponentSet components, DimensionFilter filter)
    {
        var ids = ResolveIds(components);
        var buffer = ChunkBuffer.Rent(ids.Length);
        var previous = _collectingChunks;
        _collectingChunks = buffer;

        try
        {
            fixed (int* componentIds = ids)
            {
                _query(componentIds, ids.Length, filter, CollectChunk);
            }
        }
        finally
        {
            _collectingChunks = previous;
        }

        return buffer;
    }

    [ThreadStatic]
    private static ChunkBuffer? _collectingChunks;

    private static readonly unsafe ChunkCallback CollectChunk = static (entities, comps, n, count) =>
    {
        var slots = _collectingChunks!.Append(entities, count);
        for (var i = 0; i < n; i++)
        {
            ref readonly var comp = ref comps[i];
            slots[i] = comp.HeapSelf != IntPtr.Zero
                ? new ChunkSlot(((IComponentArray)GCHandle.FromIntPtr(comp.HeapSelf).Target!).Components, comp.Stride, comp.Start)
                : new ChunkSlot(comp.Data, comp.Stride);
        }
    };


    private int[] ResolveIds(ComponentSet components) => _componentIds.GetOrAdd(components, static (set, self) =>
    {
        if (set.Types.Length == 0)
            throw new NotSupportedException(
                "An archetype with no components cannot be queried on the server: its identity there is its component set.");

        var ids = new int[set.Types.Length];

        for (var i = 0; i < ids.Length; i++)
            ids[i] = self._registry.Resolve(set.Types[i]);

        return ids;
    }, this);

    // A v1 handle always carries the revision it was created with, so every call opts into the
    // check. The relay reports an identity whose id now holds another entity as gone.
    private const byte MatchRevision = 1;

    [ThreadStatic]
    private static EntityBuffer? _collecting;

    private static readonly unsafe ChunkCallback Collect =
        static (entities, _, _, count) => new ReadOnlySpan<RawEntity>((void*)entities, count).CopyTo(_collecting!.Reserve(count));
}