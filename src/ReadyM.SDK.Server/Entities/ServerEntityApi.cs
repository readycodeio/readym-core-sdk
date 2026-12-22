using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.ECS.Worlds;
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

internal sealed class ServerEntityApi : IEntityApi, IChunkSource
{
    private readonly QueryDelegate _query;
    private readonly GetComponentSlotDelegate _getComponentSlot;
    private readonly SetComponentDelegate _setComponent;
    private readonly FindByIndexDelegate _findByIndex;
    private readonly QueryInScopeDelegate _queryInScope;
    private readonly QueryInDimensionDelegate _queryInDimension;
    private readonly QueryByIndexDelegate _queryByIndex;
    private readonly TryGetEntityScopeDelegate _tryGetEntityScope;
    private readonly IsEntityAliveDelegate _isEntityAlive;
    private readonly IsOnWorldThreadDelegate _isOnWorldThread;
    private readonly CreateLocalEntityDelegate _createLocalEntity;
    private readonly CreateLocalEntityInScopeDelegate _createLocalEntityInScope;
    private readonly CreateNetworkedEntityDelegate _createNetworkedEntity;
    private readonly CreateNetworkedEntityInScopeDelegate _createNetworkedEntityInScope;
    private readonly DeleteNetworkedEntityDelegate _deleteEntity;
    private readonly MakeResidentDelegate? _makeResident;
    private readonly EndResidencyDelegate? _endResidency;
    private readonly IsResidentDelegate? _isResident;
    private readonly TryGetResidentCellDelegate? _tryGetResidentCell;
    private readonly PlaceEntityInCellDelegate? _placeEntityInCell;
    private readonly HideEntityDelegate? _hideEntity;
    private readonly SetEntityOwnerDelegate _setEntityOwner;
    private readonly SetEntityKeepsOwnerDelegate _setEntityKeepsOwner;
    // A shape's archetype is the one under its name, which the twin answers from bind step 4b
    private readonly IArchetypeNames _names;
    private readonly ModAllComponentRegistry _registry;
    private readonly Dictionary<ComponentSet, int[]> _componentIds = new();
    private readonly ComponentIndexes _indexes = new();

    private readonly DimensionApi _dimensions;
    private QueryScope _scope = new();

    /// <summary>Whether the caller is on the thread the host runs the world on.</summary>
    internal bool IsOnWorldThread => _isOnWorldThread() != 0;

    /// <param name="dimensions">Asked for the dimension an entity is in.</param>
    public ServerEntityApi(
        EcsApiPointers pointers,
        IArchetypeNames names,
        ModAllComponentRegistry registry,
        DimensionApi dimensions)
    {
        _names = names;
        _registry = registry;
        _dimensions = dimensions;
        _query = Marshal.GetDelegateForFunctionPointer<QueryDelegate>(pointers.Query);
        _getComponentSlot = Marshal.GetDelegateForFunctionPointer<GetComponentSlotDelegate>(pointers.GetComponentSlot);
        _setComponent = Marshal.GetDelegateForFunctionPointer<SetComponentDelegate>(pointers.SetComponent);
        _findByIndex = Marshal.GetDelegateForFunctionPointer<FindByIndexDelegate>(pointers.FindByIndex);
        _queryInScope = Marshal.GetDelegateForFunctionPointer<QueryInScopeDelegate>(pointers.QueryInScope);
        _queryInDimension = Marshal.GetDelegateForFunctionPointer<QueryInDimensionDelegate>(pointers.QueryInDimension);
        _queryByIndex = Marshal.GetDelegateForFunctionPointer<QueryByIndexDelegate>(pointers.QueryByIndex);
        _tryGetEntityScope = Marshal.GetDelegateForFunctionPointer<TryGetEntityScopeDelegate>(pointers.TryGetEntityScope);
        _isEntityAlive = Marshal.GetDelegateForFunctionPointer<IsEntityAliveDelegate>(pointers.IsEntityAlive);
        _isOnWorldThread = Marshal.GetDelegateForFunctionPointer<IsOnWorldThreadDelegate>(pointers.IsOnWorldThread);
        _createLocalEntity = Marshal.GetDelegateForFunctionPointer<CreateLocalEntityDelegate>(pointers.CreateLocalEntity);
        _createLocalEntityInScope = Marshal.GetDelegateForFunctionPointer<CreateLocalEntityInScopeDelegate>(pointers.CreateLocalEntityInScope);
        _createNetworkedEntity = Marshal.GetDelegateForFunctionPointer<CreateNetworkedEntityDelegate>(pointers.CreateNetworkedEntity);
        _createNetworkedEntityInScope = Marshal.GetDelegateForFunctionPointer<CreateNetworkedEntityInScopeDelegate>(pointers.CreateNetworkedEntityInScope);
        _deleteEntity = Marshal.GetDelegateForFunctionPointer<DeleteNetworkedEntityDelegate>(pointers.DeleteNetworkedEntity);
        _makeResident = pointers.MakeResident == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<MakeResidentDelegate>(pointers.MakeResident);
        _endResidency = pointers.EndResidency == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<EndResidencyDelegate>(pointers.EndResidency);
        _isResident = pointers.IsResident == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<IsResidentDelegate>(pointers.IsResident);
        _tryGetResidentCell = pointers.TryGetResidentCell == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<TryGetResidentCellDelegate>(pointers.TryGetResidentCell);
        _placeEntityInCell = pointers.PlaceEntityInCell == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<PlaceEntityInCellDelegate>(pointers.PlaceEntityInCell);
        _hideEntity = pointers.HideEntity == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<HideEntityDelegate>(pointers.HideEntity);
        _setEntityOwner = Marshal.GetDelegateForFunctionPointer<SetEntityOwnerDelegate>(pointers.SetEntityOwner);
        _setEntityKeepsOwner = Marshal.GetDelegateForFunctionPointer<SetEntityKeepsOwnerDelegate>(pointers.SetEntityKeepsOwner);
    }

    public unsafe bool TryGetResidentCell(RawEntity rawEntity, out FullCellId cellId)
    {
        FullCellId found;
        if (_tryGetResidentCell is null || _tryGetResidentCell(rawEntity, &found) == 0)
        {
            cellId = default;
            return false;
        }

        cellId = found;
        return true;
    }

    public void PlaceInCell(RawEntity rawEntity, FullCellId cellId)
    {
        if (_placeEntityInCell is null)
            throw new NotSupportedException("This server keeps no residents.");

        if (_placeEntityInCell(rawEntity, cellId) == 0)
            throw new InvalidOperationException($"Entity {rawEntity.Id} is in a scope that is not a cell. Only an entity in a cell, a resident or an entity in no scope can be placed in a cell.");
    }

    public void Hide(RawEntity rawEntity)
    {
        if (_hideEntity is null)
            throw new NotSupportedException("This server keeps no residents.");

        if (_hideEntity(rawEntity) == 0)
            throw new InvalidOperationException($"Entity {rawEntity.Id} is neither in a cell nor a resident. Only those can be hidden.");
    }

    public void SetOwner(RawEntity rawEntity, PlayerId owner)
    {
        if (_setEntityOwner(rawEntity, owner) == 0)
            throw new InvalidEntityException($"Entity {rawEntity.Id} does not exist.");
    }

    public void SetKeepsOwner(RawEntity rawEntity, bool keepsOwner)
    {
        if (_setEntityKeepsOwner(rawEntity, keepsOwner ? (byte)1 : (byte)0) == 0)
            throw new InvalidEntityException($"Entity {rawEntity.Id} does not exist.");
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
    public RawEntity Create(Type shape, ComponentSet components, RawEntity? scope = null, PlayerId? owner = null)
    {
        _scope.RefuseIfInQuery("Creating an entity");

        var archetype = _names.GetArchetypeId(new ArchetypeName(shape.FullName!));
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

        return created;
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

    public unsafe EntityBuffer CollectByIndex<TComponent, TKey>(TKey key)
        where TComponent : struct, IIndexedComponent<TKey> where TKey : notnull
    {
        var id = _registry.GetComponentId<TComponent>();
        var buffer = EntityBuffer.Rent();
        var copy = key;
        byte result;

        var previous = _collecting;
        _collecting = buffer;

        try
        {
            result = _queryByIndex(id, &copy, Unsafe.SizeOf<TKey>(), CollectEntities);
        }
        finally
        {
            _collecting = previous;
        }

        switch (result)
        {
            case IndexResult.Done:
                return buffer;
            case IndexResult.ModOwned:
                // A mod component's index is the mod's own and holds one entity a key, so every carrier is asked
                var carriers = CollectMatching(ComponentSet.Of<TComponent>());
                for (var i = 0; i < carriers.Count; i++)
                {
                    if (Holds<TComponent, TKey>(carriers[i], id, key))
                        buffer.Append(carriers[i]);
                }

                carriers.Return();
                return buffer;
            default:
                buffer.Return();
                throw NoIndex<TComponent, TKey>();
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