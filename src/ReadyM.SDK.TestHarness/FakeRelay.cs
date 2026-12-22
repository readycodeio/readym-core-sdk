using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.Interop;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Relay.Server.Sdk.Ecs;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Entities;
using ReadyM.Native.Container;

namespace ReadyM.SDK.TestHarness;

/// <summary>
/// Stands in for the AOT relay on the other side of the interop boundary.
/// </summary>
/// <remarks>
/// It implements the ABI contract rather than reproducing the relay: archetypes of entities, a heap
/// per component in one of the two kinds the ABI allows, and the entry points the v1 server SDK
/// binds. Everything is reached the way the real thing is reached, through function pointers, so the
/// marshalling the managed mod side really pays is inside the path under test. The call counters are the
/// point of the harness: they let a test assert how often the boundary was crossed.
/// </remarks>
internal sealed class FakeRelay : IDisposable
{
    private readonly Dictionary<string, int> _idsByName = [];
    private readonly List<Func<FakeHeap>> _heapFactories = [];
    private readonly List<FakeArchetype> _archetypes = [];
    private readonly List<EntitySlot> _entities = [default];

    // The "all" twin every entity api of this relay reads its ids from, bound to this relay's lookup and freed by Dispose.
    private readonly ModAllComponentRegistry _components = new([], NullLogger<ModAllComponentRegistry>.Instance);

    // Rooted, so the GC cannot collect a delegate whose function pointer is already handed out.
    private readonly QueryDelegate _query;
    private readonly SetComponentDelegate _setComponent;
    private readonly FindByIndexDelegate _findByIndex;
    private readonly QueryInScopeDelegate _queryInScope;
    private readonly QueryInDimensionDelegate _queryInDimension;
    private readonly QueryByIndexDelegate _queryByIndex;
    private readonly TryGetEntityScopeDelegate _tryGetEntityScope;
    private readonly CreateLocalEntityInScopeDelegate _createLocalEntityInScope;
    private readonly GetComponentSlotDelegate _getComponentSlot;
    private readonly IsEntityAliveDelegate _isEntityAlive;
    private readonly MakeResidentDelegate _makeResident;
    private readonly EndResidencyDelegate _endResidency;
    private readonly IsResidentDelegate _isResident;
    private readonly TryGetResidentCellDelegate _tryGetResidentCell;
    private readonly PlaceEntityInCellDelegate _placeEntityInCell;
    private readonly HideEntityDelegate _hideEntity;
    private readonly SetEntityOwnerDelegate _setEntityOwner;
    private readonly SetEntityKeepsOwnerDelegate _setEntityKeepsOwner;
    private readonly HashSet<int> _residents = [];

    /// <summary>The cell each entity was last placed in.</summary>
    internal Dictionary<int, FullCellId> PlacedIn { get; } = [];

    /// <summary>The entities hidden and not placed since.</summary>
    internal HashSet<int> Hidden { get; } = [];

    /// <summary>The owner each entity was last given.</summary>
    internal Dictionary<int, PlayerId> GivenOwners { get; } = [];

    /// <summary>The entities told to keep their owner.</summary>
    internal HashSet<int> KeepingOwner { get; } = [];
    private readonly GetComponentIdByNameDelegate _getComponentIdByName;
    private readonly RegisterArchetypeDelegate _registerArchetype;
    private readonly ModifyArchetypeDelegate _modifyArchetype;
    private readonly CompleteModArchetypeRegistrationDelegate _completeArchetypes;
    private readonly TryGetArchetypeIdDelegate _tryGetArchetypeId;
    private readonly TryGetNameDelegate _tryGetName;
    private readonly CreateLocalEntityDelegate _createLocalEntity;
    private readonly DeleteNetworkedEntityDelegate _deleteEntity;

    /// <summary>The thread that built the relay stands in for the world's, the way a test drives everything from one.</summary>
    private readonly IsOnWorldThreadDelegate _isOnWorldThread;

    // The v0 api binds every pointer in the bundle at construction, so none may be zero. These
    // stand in for the parts of the relay this harness does not model; calling one says so.
    private readonly CreateNetworkedEntityDelegate _createNetworked;
    private readonly CreateNetworkedPlayerEntityDelegate _createNetworkedPlayer = static (_, _, _, _) => throw NotModelled();
    private readonly CreateNetworkedAreaEntityDelegate _createNetworkedArea = static (_, _, _, _) => throw NotModelled();
    private readonly CreateNetworkedCellEntityDelegate _createNetworkedCell = static (_, _, _, _) => throw NotModelled();
    private readonly CreateNetworkedEntityInScopeDelegate _createNetworkedInScope;
    private readonly DeleteEntityTreeDelegate _deleteTree = static (_, _) => throw NotModelled();
    private readonly SetParentDelegate _setParent = static (_, _) => throw NotModelled();
    private readonly GetParentDelegate _getParent = static _ => throw NotModelled();
    private readonly GetChildrenDelegate _getChildren = static (_, _, _) => throw NotModelled();
    private readonly unsafe TryGetAreaScopeEntityDelegate _tryGetAreaScope = static (_, _) => throw NotModelled();
    private readonly CreateAreaScopeEntityDelegate _createAreaScope = static _ => throw NotModelled();
    private readonly unsafe TryGetCellScopeEntityDelegate _tryGetCellScope = static (_, _) => throw NotModelled();
    private readonly CreateCellScopeEntityDelegate _createCellScope = static _ => throw NotModelled();
    private readonly unsafe TryGetEntityCellDelegate _tryGetEntityCell = static (_, _) => throw NotModelled();

    // The dimension api binds every pointer too; only an entity's dimension is modelled, from SetDimension
    private readonly EntityDimensionDelegate _entityDimension;
    private readonly unsafe CreateDimensionDelegate _createDimension = static (_, _) => throw NotModelled();
    private readonly DeleteDimensionDelegate _deleteDimension = static _ => throw NotModelled();
    private readonly SetPlayerDimensionDelegate _setPlayerDimension = static (_, _) => throw NotModelled();
    private readonly DimensionExistsDelegate _dimensionExists = static _ => throw NotModelled();
    private readonly unsafe TryFindDimensionDelegate _tryFindDimension = static (_, _) => throw NotModelled();
    private readonly PlayerDimensionDelegate _playerDimension = static _ => throw NotModelled();
    private readonly CurrentDimensionDelegate _currentDimension = static _ => throw NotModelled();
    private readonly IsEntityOriginDimensionDelegate _isEntityOriginDimension = static (_, _) => throw NotModelled();
    private readonly ResolveAreaDelegate _resolveArea = static (_, _) => throw NotModelled();

    private static NotSupportedException NotModelled([CallerMemberName] string member = "")
        => new($"The fake relay does not model {member}.");

    // Each archetype's component ids, keyed by the id itself, because ArchetypeId keeps its byte to itself.
    private readonly Dictionary<ArchetypeId, int[]> _archetypeShapes = [];

    // The shapes' twin every entity api of this relay asks for archetype ids, built and bound by RegisterShapes
    private ModArchetypeRegistry? _shapes;

    internal unsafe FakeRelay()
    {
        _query = QueryImpl;
        _setComponent = SetComponentImpl;
        _findByIndex = FindByIndexImpl;
        _queryInScope = QueryInScopeImpl;
        _queryInDimension = QueryInDimensionImpl;
        _queryByIndex = QueryByIndexImpl;
        _tryGetEntityScope = TryGetEntityScopeImpl;
        _makeResident = MakeResidentImpl;
        _endResidency = EndResidencyImpl;
        _isResident = IsResidentImpl;
        _tryGetResidentCell = TryGetResidentCellImpl;
        _placeEntityInCell = PlaceEntityInCellImpl;
        _hideEntity = HideEntityImpl;
        _setEntityOwner = SetEntityOwnerImpl;
        _setEntityKeepsOwner = SetEntityKeepsOwnerImpl;
        _createLocalEntityInScope = CreateLocalEntityInScopeImpl;
        _getComponentSlot = GetComponentSlotImpl;
        _isEntityAlive = IsEntityAliveImpl;
        _getComponentIdByName = GetComponentIdByNameImpl;
        _registerArchetype = RegisterArchetypeImpl;
        _modifyArchetype = ModifyArchetypeImpl;
        _completeArchetypes = CompleteArchetypesImpl;
        _tryGetArchetypeId = TryGetArchetypeIdImpl;
        _tryGetName = TryGetNameImpl;
        _createLocalEntity = CreateLocalEntityImpl;
        _createNetworked = CreateNetworkedEntityImpl;
        _createNetworkedInScope = CreateNetworkedEntityInScopeImpl;
        _deleteEntity = DeleteEntityImpl;
        _entityDimension = DimensionOf;

        var world = Thread.CurrentThread;
        _isOnWorldThread = () => Thread.CurrentThread == world ? (byte)1 : (byte)0;

        _components.BindIds(new ModAllComponentRegistry.NativeBinding
        {
            TryGetComponentId = Marshal.GetFunctionPointerForDelegate(_getComponentIdByName),
        });
    }

    public void Dispose()
    {
        foreach (var archetype in _archetypes)
            archetype.Dispose();

        _components.Dispose();
    }

    internal int QueryCalls { get; private set; }

    internal int SlotCalls { get; private set; }

    internal int AliveCalls { get; private set; }

    internal int CreateCalls { get; private set; }

    internal int DeleteCalls { get; private set; }

    internal void ResetCounters()
        => (QueryCalls, SlotCalls, AliveCalls, CreateCalls, DeleteCalls, SetComponentCalls, FindByIndexCalls)
            = (0, 0, 0, 0, 0, 0, 0);

    internal EcsApiPointers Pointers => new()
    {
        Query = Marshal.GetFunctionPointerForDelegate(_query),
        GetComponentSlot = Marshal.GetFunctionPointerForDelegate(_getComponentSlot),
        SetComponent = Marshal.GetFunctionPointerForDelegate(_setComponent),
        FindByIndex = Marshal.GetFunctionPointerForDelegate(_findByIndex),
        QueryInScope = Marshal.GetFunctionPointerForDelegate(_queryInScope),
        QueryInDimension = Marshal.GetFunctionPointerForDelegate(_queryInDimension),
        QueryByIndex = Marshal.GetFunctionPointerForDelegate(_queryByIndex),
        TryGetEntityScope = Marshal.GetFunctionPointerForDelegate(_tryGetEntityScope),
        CreateLocalEntityInScope = Marshal.GetFunctionPointerForDelegate(_createLocalEntityInScope),
        IsEntityAlive = Marshal.GetFunctionPointerForDelegate(_isEntityAlive),
        CreateLocalEntity = Marshal.GetFunctionPointerForDelegate(_createLocalEntity),
        DeleteNetworkedEntity = Marshal.GetFunctionPointerForDelegate(_deleteEntity),
        CreateNetworkedEntity = Marshal.GetFunctionPointerForDelegate(_createNetworked),
        CreateNetworkedPlayerEntity = Marshal.GetFunctionPointerForDelegate(_createNetworkedPlayer),
        CreateNetworkedAreaEntity = Marshal.GetFunctionPointerForDelegate(_createNetworkedArea),
        CreateNetworkedCellEntity = Marshal.GetFunctionPointerForDelegate(_createNetworkedCell),
        CreateNetworkedEntityInScope = Marshal.GetFunctionPointerForDelegate(_createNetworkedInScope),
        DeleteEntityTree = Marshal.GetFunctionPointerForDelegate(_deleteTree),
        SetParent = Marshal.GetFunctionPointerForDelegate(_setParent),
        GetParent = Marshal.GetFunctionPointerForDelegate(_getParent),
        GetChildren = Marshal.GetFunctionPointerForDelegate(_getChildren),
        TryGetAreaScopeEntity = Marshal.GetFunctionPointerForDelegate(_tryGetAreaScope),
        CreateAreaScopeEntity = Marshal.GetFunctionPointerForDelegate(_createAreaScope),
        TryGetCellScopeEntity = Marshal.GetFunctionPointerForDelegate(_tryGetCellScope),
        CreateCellScopeEntity = Marshal.GetFunctionPointerForDelegate(_createCellScope),
        TryGetEntityCell = Marshal.GetFunctionPointerForDelegate(_tryGetEntityCell),
        IsOnWorldThread = Marshal.GetFunctionPointerForDelegate(_isOnWorldThread),
        MakeResident = Marshal.GetFunctionPointerForDelegate(_makeResident),
        EndResidency = Marshal.GetFunctionPointerForDelegate(_endResidency),
        IsResident = Marshal.GetFunctionPointerForDelegate(_isResident),
        TryGetResidentCell = Marshal.GetFunctionPointerForDelegate(_tryGetResidentCell),
        PlaceEntityInCell = Marshal.GetFunctionPointerForDelegate(_placeEntityInCell),
        HideEntity = Marshal.GetFunctionPointerForDelegate(_hideEntity),
        SetEntityOwner = Marshal.GetFunctionPointerForDelegate(_setEntityOwner),
        SetEntityKeepsOwner = Marshal.GetFunctionPointerForDelegate(_setEntityKeepsOwner)
    };

    internal DimensionApiPointers Dimensions => new()
    {
        Create = Marshal.GetFunctionPointerForDelegate(_createDimension),
        Delete = Marshal.GetFunctionPointerForDelegate(_deleteDimension),
        SetPlayerDimension = Marshal.GetFunctionPointerForDelegate(_setPlayerDimension),
        Exists = Marshal.GetFunctionPointerForDelegate(_dimensionExists),
        TryFind = Marshal.GetFunctionPointerForDelegate(_tryFindDimension),
        PlayerDimension = Marshal.GetFunctionPointerForDelegate(_playerDimension),
        CurrentDimension = Marshal.GetFunctionPointerForDelegate(_currentDimension),
        EntityDimension = Marshal.GetFunctionPointerForDelegate(_entityDimension),
        IsEntityOriginDimension = Marshal.GetFunctionPointerForDelegate(_isEntityOriginDimension),
        ResolveArea = Marshal.GetFunctionPointerForDelegate(_resolveArea),
    };

    /// <summary>
    /// Stands in for ModArchetypeRegistration and the sealed ArchetypeRegistry: builds the shapes' twin over the
    /// assembly's archetype registrations, with the change components' filter as the managed mod side's container has
    /// it, and binds it to this relay's three calls and two lookups.
    /// </summary>
    internal void RegisterShapes(Assembly assembly)
    {
        if (_shapes is not null)
            throw new InvalidOperationException("The fake relay registers its shapes once.");

        var collected = new ReplicatedShapeRegistration.CollectedFixMe<IArchetypeRegistration>();
        collected.Registrations.Add(new ArchetypeChangeComponentRegistration(ServerSideSettings.ServerSide()));
        GeneratedShapes.RegisterArchetypesFixMe(collected, assembly);

        var binding = new ModArchetypeRegistry.NativeBinding
        {
            RegisterArchetype = Marshal.GetFunctionPointerForDelegate(_registerArchetype),
            ModifyArchetype = Marshal.GetFunctionPointerForDelegate(_modifyArchetype),
            Complete = Marshal.GetFunctionPointerForDelegate(_completeArchetypes),
            TryGetArchetypeId = Marshal.GetFunctionPointerForDelegate(_tryGetArchetypeId),
            TryGetName = Marshal.GetFunctionPointerForDelegate(_tryGetName),
        };

        _shapes = new ModArchetypeRegistry(collected.Registrations);
        _shapes.Bind(binding);
        _shapes.BindIds(binding);
    }

    /// <summary>The tags an archetype was registered with, which a test reads instead of a schema.</summary>
    internal IReadOnlyList<string> TagsOn(ArchetypeId archetype)
        => _archetypeTags.TryGetValue(archetype, out var tags) ? tags : [];

    /// <summary>The archetype registered under the name, as the sealed ArchetypeRegistry answers.</summary>
    internal ArchetypeId ArchetypeNamed(ArchetypeName name)
        => _archetypeIds.TryGetValue(name.Value, out var id) ? id : throw new InvalidOperationException($"No archetype named '{name}'.");

    /// <summary>Whether the archetype was registered replicated, as the sealed ArchetypeRegistry answers.</summary>
    internal bool IsReplicated(ArchetypeId archetype) => _replicated.Contains(archetype);

    // -- world building, done by a test rather than across the boundary ------------------------

    /// <summary>A component the AOT side owns: blittable, pinned, reachable by address.</summary>
    internal void RegisterBlittable<T>() where T : struct => Register<T>(static () => new PinnedHeap<T>());

    /// <summary>
    /// A component the relay owns and indexes, which is the case a mod cannot maintain itself.
    /// </summary>
    internal void RegisterIndexed<T, TValue>()
        where T : struct, IIndexedComponent<TValue>
        where TValue : unmanaged
    {
        Register<T>(static () => new PinnedHeap<T>());
        _indexes[_heapFactories.Count - 1] = new FakeIndex<T, TValue>();
    }

    private readonly Dictionary<int, FakeIndex> _indexes = new();

    /// <summary>Counts what a mod could not do for itself, so a test can tell the paths apart.</summary>
    internal int SetComponentCalls { get; private set; }

    internal int FindByIndexCalls { get; private set; }

    internal int QueryInScopeCalls { get; private set; }

    internal int CreateInScopeCalls { get; private set; }

    /// <summary>Creates the entity and links it to the scope, which is what the relay does.</summary>
    private RawEntity CreateLocalEntityInScopeImpl(ArchetypeId archetype, RawEntity scope)
    {
        CreateInScopeCalls++;

        if (!Resolve(scope, 1, out _))
            return default;

        var entity = CreateLocalEntityImpl(archetype);

        PutInScope(entity, scope);
        return entity;
    }

    /// <summary>Which scope each entity sits in, which is the link the relay reads from InScopeComponent.</summary>
    private readonly Dictionary<int, RawEntity> _scopes = new();

    /// <summary>Puts an entity in a scope, as creating one inside a scope would.</summary>
    internal void PutInScope(RawEntity entity, RawEntity scope) => _scopes[entity.Id] = scope;

    // The harness has no cells of its own, so any scope stands for the cell a resident needs
    private byte MakeResidentImpl(RawEntity entity)
    {
        if (!_scopes.ContainsKey(entity.Id))
            return 0;

        _residents.Add(entity.Id);
        return 1;
    }

    /// <summary>Says which cell an entity stands in, which the harness cannot tell from its scope.</summary>
    internal void StandIn(RawEntity entity, FullCellId cellId) => PlacedIn[entity.Id] = cellId;

    private unsafe byte TryGetResidentCellImpl(RawEntity entity, FullCellId* cellId)
    {
        if (!_residents.Contains(entity.Id) || !PlacedIn.TryGetValue(entity.Id, out var cell))
            return 0;

        *cellId = cell;
        return 1;
    }

    // The harness keeps no cells, so a placed entity stays in the scope it had and the cell is only recorded
    private byte PlaceEntityInCellImpl(RawEntity entity, FullCellId cellId)
    {
        _residents.Add(entity.Id);
        Hidden.Remove(entity.Id);
        PlacedIn[entity.Id] = cellId;
        return 1;
    }

    private byte HideEntityImpl(RawEntity entity)
    {
        if (!_scopes.ContainsKey(entity.Id) && !_residents.Contains(entity.Id))
            return 0;

        _residents.Add(entity.Id);
        Hidden.Add(entity.Id);
        return 1;
    }

    private byte SetEntityOwnerImpl(RawEntity entity, PlayerId owner)
    {
        GivenOwners[entity.Id] = owner;
        return 1;
    }

    private byte SetEntityKeepsOwnerImpl(RawEntity entity, byte keepsOwner)
    {
        if (keepsOwner != 0)
            KeepingOwner.Add(entity.Id);
        else
            KeepingOwner.Remove(entity.Id);

        return 1;
    }

    private byte EndResidencyImpl(RawEntity entity)
        => _scopes.ContainsKey(entity.Id) && _residents.Remove(entity.Id) ? (byte)1 : (byte)0;

    private byte IsResidentImpl(RawEntity entity)
        => _residents.Contains(entity.Id) ? (byte)1 : (byte)0;

    /// <summary>The scope an entity sits in, one step up, which is the link the relay reads.</summary>
    private unsafe byte TryGetEntityScopeImpl(RawEntity entity, RawEntity* scope)
    {
        if (!_scopes.TryGetValue(entity.Id, out var holder))
            return 0;

        *scope = holder;
        return 1;
    }

    /// <summary>
    /// The entities a scope holds that carry every requested component, found from the links
    /// pointing at the scope rather than by scanning, which is what the relay does.
    /// </summary>
    private unsafe void QueryInScopeImpl(int* componentIds, int n, RawEntity scope, EntityListCallback callback)
    {
        QueryInScopeCalls++;

        var wanted = new int[n];

        for (var i = 0; i < n; i++)
            wanted[i] = componentIds[i];

        var matched = new List<RawEntity>();

        foreach (var (id, holder) in _scopes)
        {
            if (holder != scope || !Resolve(RawEntities.From(id, _entities[id].Revision), 1, out var slot))
                continue;

            if (wanted.All(component => slot.Archetype.HeapOrNull(component) is not null))
                matched.Add(RawEntities.From(id, _entities[id].Revision));
        }

        var entities = matched.ToArray();

        fixed (RawEntity* buffer = entities)
            callback(entities.Length == 0 ? IntPtr.Zero : (IntPtr)buffer, entities.Length);
    }

    /// <summary>
    /// Writes the whole component and moves it in the index, which is what the relay does by
    /// assigning through Friflo rather than through the address a slot carries.
    /// </summary>
    private unsafe byte SetComponentImpl(RawEntity entity, byte matchRevision, int componentType, void* data, int size)
    {
        SetComponentCalls++;

        if (!_indexes.TryGetValue(componentType, out var index))
            return IndexResult.NoIndex;

        if (!Resolve(entity, matchRevision, out var slot))
            return 0;

        var heap = slot.Archetype.HeapOrNull(componentType);

        if (heap is null || size != heap.Stride)
            return 0;

        index.Forget(heap.GetValue(slot.Row), entity);
        heap.SetValue(slot.Row, index.Read((IntPtr)data));
        index.Remember(heap.GetValue(slot.Row), entity);

        return 1;
    }

    private unsafe byte FindByIndexImpl(int componentType, void* value, int size, RawEntity* found)
    {
        FindByIndexCalls++;

        *found = default;

        // As the relay does: a mod component's index is the mod's own, so only the relay's can be missing.
        if (!_indexes.TryGetValue(componentType, out var index))
            return _modOwned.Contains(componentType) ? IndexResult.ModOwned : IndexResult.NoIndex;

        if (!index.TryFind((IntPtr)value, out var entity))
            return IndexResult.Missed;

        *found = entity;
        return IndexResult.Done;
    }

    private unsafe byte QueryByIndexImpl(int componentType, void* value, int size, EntityListCallback callback)
    {
        if (!_indexes.TryGetValue(componentType, out var index))
            return _modOwned.Contains(componentType) ? IndexResult.ModOwned : IndexResult.NoIndex;

        var matched = new List<RawEntity>();
        index.FindAll((IntPtr)value, matched);
        var entities = matched.ToArray();

        fixed (RawEntity* buffer = entities)
            callback(entities.Length == 0 ? IntPtr.Zero : (IntPtr)buffer, entities.Length);

        return IndexResult.Done;
    }

    /// <summary>
    /// A dimension's entities: those a test placed with <see cref="SetDimension"/>, as a scope's are those it put with
    /// <see cref="PutInScope"/>.
    /// </summary>
    private unsafe void QueryInDimensionImpl(int* componentIds, int n, DimensionId dimension, EntityListCallback callback)
    {
        var wanted = new int[n];

        for (var i = 0; i < n; i++)
            wanted[i] = componentIds[i];

        var matched = new List<RawEntity>();

        foreach (var (id, placed) in _dimensions)
        {
            var entity = RawEntities.From(id, _entities[id].Revision);

            if (placed != dimension || !Resolve(entity, 1, out var slot))
                continue;

            if (wanted.All(component => slot.Archetype.HeapOrNull(component) is not null))
                matched.Add(entity);
        }

        var entities = matched.ToArray();

        fixed (RawEntity* buffer = entities)
            callback(entities.Length == 0 ? IntPtr.Zero : (IntPtr)buffer, entities.Length);
    }

    /// <summary>
    /// A component a mod owns: reachable only through its heap handle, so managed fields are allowed.
    /// </summary>
    internal void RegisterManaged<T>() where T : struct
    {
        Register<T>(static () => new ManagedHeap<T>());
        _modOwned.Add(_heapFactories.Count - 1);
    }

    private readonly HashSet<int> _modOwned = [];

    /// <summary>
    /// Registers a component this assembly cannot name, which is any component belonging to another
    /// mod. Reflection is fine here: registration happens once, at setup.
    /// </summary>
    internal void RegisterUnnamed(Type component)
    {
        if (_idsByName.ContainsKey(component.FullName!))
            return;

        var heap = typeof(PinnedHeap<>).MakeGenericType(component);

        _idsByName[component.FullName!] = _heapFactories.Count;
        _modOwned.Add(_heapFactories.Count);
        _heapFactories.Add(() => (FakeHeap)Activator.CreateInstance(heap, nonPublic: true)!);
    }

    private void Register<T>(Func<FakeHeap> factory) where T : struct
    {
        _idsByName[typeof(T).FullName!] = _heapFactories.Count;
        _heapFactories.Add(factory);
    }

    private RawEntity Create(int[] componentIds)
    {
        var archetype = GetOrCreateArchetype(componentIds);
        var row = archetype.AppendRow();
        var entity = RawEntities.From(_entities.Count, 1);

        _entities.Add(new EntitySlot { Archetype = archetype, Row = row, Revision = 1, Alive = true });
        archetype.Entities[row] = entity;

        return entity;
    }

    internal RawEntity Create(params Type[] componentTypes)
        => Create(componentTypes.Select(IdOf).OrderBy(id => id).ToArray());

    internal void Kill(RawEntity entity) => _entities[entity.Id] = _entities[entity.Id] with { Alive = false };

    /// <summary>
    /// Hands a dead entity's id straight back out under a new revision, which is what the check is for.
    /// </summary>
    internal RawEntity Recycle(RawEntity entity)
    {
        var slot = _entities[entity.Id];
        var revision = (short)(slot.Revision + 1);
        var revived = RawEntities.From(entity.Id, revision);

        _entities[entity.Id] = slot with { Revision = revision, Alive = true };
        slot.Archetype.Entities[slot.Row] = revived;

        return revived;
    }

    internal void Set<T>(RawEntity entity, T value) where T : struct
    {
        var slot = _entities[entity.Id];
        slot.Archetype.HeapOf(IdOf(typeof(T))).SetValue(slot.Row, value);
    }

    internal T Get<T>(RawEntity entity) where T : struct
    {
        var slot = _entities[entity.Id];
        return (T)slot.Archetype.HeapOf(IdOf(typeof(T))).GetValue(slot.Row);
    }

    /// <summary>Which of the two heap kinds a component landed in, so a test can pin that it covers both.</summary>
    internal bool IsManaged<T>(RawEntity entity) where T : struct
        => _entities[entity.Id].Archetype.HeapOf(IdOf(typeof(T))) is ManagedHeap<T>;

    /// <summary>
    /// The v1 server api bound to this relay, wired the way the managed mod side wires it: over an "all" twin with no
    /// registrations whose id lookups are bound to this relay's.
    /// </summary>
    internal ServerEntityApi CreateEntityApi()
    {
        var api = new ServerEntityApi(Pointers,
            _shapes ?? throw new InvalidOperationException("Register the shapes before creating the entity api."),
            _components, new DimensionApi(Dimensions));

        _componentsById ??= new ComponentsById(this, api);
        return api;
    }

    // What the post-create callback reads an entity's components through, over the first entity api built
    private ComponentsById? _componentsById;

    /// <summary>An entity's components by its id, through an entity api of this relay, as the real callback reads them.</summary>
    private sealed class ComponentsById(FakeRelay relay, ServerEntityApi api) : IComponentsById
    {
        public bool Has<T>(int entityId) where T : struct, IComponent
            => relay._idsByName.TryGetValue(typeof(T).FullName!, out var id)
               && relay._entities[entityId].Archetype.HeapOrNull(id) is not null;

        public ref T Ref<T>(int entityId) where T : struct, IComponent
            => ref api.Locate(RawEntities.From(entityId, relay._entities[entityId].Revision), relay.IdOf(typeof(T))).As<T>();
    }

    /// <summary>The id the relay assigned, for a caller that drives Query itself rather than through the SDK.</summary>
    internal int ComponentId<T>() where T : struct => IdOf(typeof(T));

    private int IdOf(Type type) => _idsByName.TryGetValue(type.FullName!, out var id)
        ? id
        : throw new InvalidOperationException($"{type.Name} was never registered with the fake relay.");

    private FakeArchetype GetOrCreateArchetype(int[] ids)
    {
        foreach (var candidate in _archetypes)
            if (candidate.ComponentIds.AsSpan().SequenceEqual(ids))
                return candidate;

        var created = new FakeArchetype(ids, [.. ids.Select(id => _heapFactories[id]())]);
        _archetypes.Add(created);

        return created;
    }

    // -- the entry points the v1 server SDK binds ----------------------------------------------

    // What the twin carried over, staged until Complete, as ModArchetypeRegistration stages it
    private readonly List<(string Name, bool Replicated, List<string> Components, List<string> Tags)> _registeredArchetypes = [];
    private readonly List<(string Name, string[] Components, string[] Tags)> _modifiedArchetypes = [];

    // Handed out at Complete, as ArchetypeRegistry's seal hands them out
    private readonly Dictionary<string, ArchetypeId> _archetypeIds = [];
    private readonly Dictionary<ArchetypeId, string> _archetypeNames = [];
    private readonly Dictionary<ArchetypeId, List<string>> _archetypeTags = [];
    private readonly HashSet<ArchetypeId> _replicated = [];

    private void RegisterArchetypeImpl(
        NativeString256 name, byte replicated, NativeList<NativeString256> components, NativeList<NativeString256> tags)
        => _registeredArchetypes.Add((name.ToString(), replicated != 0, [.. components.Select(c => c.ToString())],
            [.. tags.Select(t => t.ToString())]));

    private void ModifyArchetypeImpl(NativeString256 name, NativeList<NativeString256> components, NativeList<NativeString256> tags)
        => _modifiedArchetypes.Add((name.ToString(), [.. components.Select(c => c.ToString())], [.. tags.Select(t => t.ToString())]));

    // Folds each modification in and hands the ids out: replicated first, then by ordinal name
    private void CompleteArchetypesImpl()
    {
        foreach (var (name, components, tags) in _modifiedArchetypes)
        {
            var target = _registeredArchetypes.FindIndex(archetype => archetype.Name == name);

            if (target < 0)
                throw new InvalidOperationException($"No archetype named '{name}' is registered, but a modification adds to it.");

            _registeredArchetypes[target].Components.AddRange(components);
            _registeredArchetypes[target].Tags.AddRange(tags);
        }

        var next = 0;

        foreach (var archetype in _registeredArchetypes
                     .OrderByDescending(archetype => archetype.Replicated)
                     .ThenBy(archetype => archetype.Name, StringComparer.Ordinal))
        {
            var id = new ArchetypeId((byte)next++);

            _archetypeShapes[id] = [.. archetype.Components.Select(component => _idsByName.TryGetValue(component, out var componentId)
                ? componentId
                : throw new InvalidOperationException($"The archetype '{archetype.Name}' holds {component}, which the fake relay never registered."))
                .Distinct().Order()];
            _archetypeIds[archetype.Name] = id;
            _archetypeNames[id] = archetype.Name;
            _archetypeTags[id] = [.. archetype.Tags.Distinct()];

            if (archetype.Replicated)
                _replicated.Add(id);
        }
    }

    private unsafe byte TryGetArchetypeIdImpl(NativeString256 name, ArchetypeId* archetypeId)
    {
        var found = _archetypeIds.TryGetValue(name.ToString(), out var id);
        *archetypeId = id;
        return found ? (byte)1 : (byte)0;
    }

    private unsafe byte TryGetNameImpl(ArchetypeId archetypeId, NativeString256* name)
    {
        if (!_archetypeNames.TryGetValue(archetypeId, out var found))
            return 0;

        *name = new NativeString256(found, false);
        return 1;
    }

    /// <summary>Creates the entity, then runs what the real relay's post-create callback runs for an entity made here.</summary>
    private RawEntity CreateLocalEntityImpl(ArchetypeId archetype)
    {
        CreateCalls++;
        var entity = Create(_archetypeShapes[archetype]);

        ExtensionNativeInit.Run(entity, _componentsById ?? throw new InvalidOperationException(
            "The relay creates an entity only through an entity api it built."), local: true);

        return entity;
    }

    /// <summary>What the relay knows about an entity it made over the network, which a local one has none of.</summary>
    internal readonly record struct Networked(ArchetypeId Archetype, PlayerId? Owner, RawEntity? Scope);

    private readonly Dictionary<int, Networked> _networked = new();

    /// <summary>Null for an entity the relay made locally, which is what nothing else can ask.</summary>
    internal Networked? NetworkedOf(RawEntity entity)
        => _networked.TryGetValue(entity.Id, out var made) ? made : null;

    private RawEntity CreateNetworkedEntityImpl(ArchetypeId archetype, byte hasOwnerOverride, PlayerId ownerOverride)
    {
        var entity = CreateLocalEntityImpl(archetype);

        _networked[entity.Id] = new Networked(archetype, hasOwnerOverride != 0 ? ownerOverride : null, null);
        return entity;
    }

    private RawEntity CreateNetworkedEntityInScopeImpl(
        ArchetypeId archetype, RawEntity scope, byte hasOwnerOverride, PlayerId ownerOverride)
    {
        CreateInScopeCalls++;

        if (!Resolve(scope, 1, out _))
            return default;

        var entity = CreateNetworkedEntityImpl(archetype, hasOwnerOverride, ownerOverride);

        PutInScope(entity, scope);
        _networked[entity.Id] = _networked[entity.Id] with { Scope = scope };
        return entity;
    }

    private int DeleteEntityImpl(RawEntity entity, byte matchRevision)
    {
        DeleteCalls++;

        if (!Resolve(entity, matchRevision, out var slot))
            return 0;

        var moved = slot.Archetype.RemoveRow(slot.Row);

        if (moved.Id != 0)
            _entities[moved.Id] = _entities[moved.Id] with { Row = slot.Row };

        _entities[entity.Id] = slot with { Alive = false };
        return 1;
    }

    private byte IsEntityAliveImpl(RawEntity entity, byte matchRevision)
    {
        AliveCalls++;
        return Resolve(entity, matchRevision, out _) ? (byte)1 : (byte)0;
    }

    private unsafe void GetComponentSlotImpl(RawEntity entity, byte matchRevision, int componentType, ComponentSlot* slot)
    {
        SlotCalls++;
        *slot = default;

        if (!Resolve(entity, matchRevision, out var found))
            return;

        var heap = found.Archetype.HeapOrNull(componentType);

        if (heap is not null)
            *slot = heap.SlotAt(found.Row);
    }

    // An entity no test placed is shared, as one in no dimension's scope is on the host.
    private readonly Dictionary<int, DimensionId> _dimensions = [];

    /// <summary>Places an entity in a dimension: what its scope's key would say of it on the host.</summary>
    internal void SetDimension(RawEntity entity, DimensionId dimension) => _dimensions[entity.Id] = dimension;

    internal DimensionId DimensionOf(RawEntity entity)
        => _dimensions.TryGetValue(entity.Id, out var dimension) ? dimension : DimensionId.Shared;

    private unsafe void QueryImpl(int* componentIds, int n, ChunkCallback callback)
    {
        QueryCalls++;

        var wanted = new int[n];

        for (var i = 0; i < n; i++)
            wanted[i] = componentIds[i];

        var comps = stackalloc ChunkComponent[n];

        foreach (var archetype in _archetypes)
        {
            if (archetype.Count == 0 || !archetype.Fill(wanted, comps))
                continue;

            // As the relay does it: one scratch buffer refilled per archetype, pinned only for the
            // call. Anything the callee keeps reading afterwards is reading the next chunk's
            // entities, or unpinned memory. See RawEntityScratch on the relay side.
            var identities = Scratch(archetype.Count);

            archetype.Entities.AsSpan(0, archetype.Count).CopyTo(identities);

            fixed (RawEntity* entities = identities)
                callback((IntPtr)entities, comps, n, archetype.Count);
        }
    }

    [ThreadStatic]
    private static RawEntity[]? _scratch;

    private static RawEntity[] Scratch(int count)
    {
        if (_scratch is null || _scratch.Length < count)
            _scratch = new RawEntity[Math.Max(count, 512)];

        return _scratch;
    }

    private int GetComponentIdByNameImpl(NativeString256 typeName)
        => _idsByName.TryGetValue(typeName.ToManaged(), out var id) ? id : -1;

    private bool Resolve(RawEntity entity, byte matchRevision, out EntitySlot slot)
    {
        slot = default;

        if (entity.Id <= 0 || entity.Id >= _entities.Count)
            return false;

        var candidate = _entities[entity.Id];

        if (!candidate.Alive || (matchRevision != 0 && candidate.Revision != entity.Revision))
            return false;

        slot = candidate;
        return true;
    }

    private readonly record struct EntitySlot
    {
        internal FakeArchetype Archetype { get; init; }

        internal int Row { get; init; }

        internal short Revision { get; init; }

        internal bool Alive { get; init; }
    }
}
