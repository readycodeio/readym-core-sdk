using System.Collections.Concurrent;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Mapping;
using ReadyM.Api.Mapping.Data;
using ReadyM.Api.Mapping.Policies.Data;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Access;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Exceptions;

namespace ReadyM.SDK.Client.Entities;

internal interface IClientFieldWrites
{
    bool Override<TShape>(TShape shape, IEnumerable<KeyValuePair<string, object>> fields) where TShape : struct, IArchetypeQueryable;
    void Predict<TShape>(TShape shape, IEnumerable<KeyValuePair<string, object>> fields) where TShape : struct, IArchetypeQueryable;
}

internal sealed class ClientEntityApi : IClientEntityApi
{
    private readonly EntityStore _store;
    private readonly ILogger<ClientEntityApi> _logger;

    // A shape's archetype is the one under its name in the client's ArchetypeRegistry
    private readonly IArchetypeNames _names;

    // Null in a game with no mapping to the game's objects
    private readonly IMappingPolicyDirectory? _policies;

    /// <summary>The registry an archetype is registered with.</summary>
    private readonly ArchetypeRegistry _archetypes;

    /// <summary>Null in a game with no networking, which is every local-only session and most tests.</summary>
    private readonly INetworkedEntityManager? _networked;

    /// <summary>Null in a world that does not predict networked events.</summary>
    private readonly GuessedValueRegistry? _guessedValues;

    private readonly ShapeMappingRegistry _shapeMappingRegistry;

    private readonly ConcurrentDictionary<Type, IMappingDataPolicy<Entity>?> _policyOf = new();
    private QueryScope _scope = new();

    public ClientEntityApi(
        EntityStore store,
        ILogger<ClientEntityApi> logger,
        IArchetypeNames names,
        ArchetypeRegistry archetypes,
        ShapeMappingRegistry shapeMappingRegistry,
        IMappingPolicyDirectory? policies = null,
        INetworkedEntityManager? networked = null,
        GuessedValueRegistry? guessedValues = null,
        IClientFieldWrites? fieldWrites = null)
    {
        _store = store;
        _logger = logger;
        _names = names;
        _archetypes = archetypes;
        _policies = policies;
        _networked = networked;
        _guessedValues = guessedValues;
        _shapeMappingRegistry = shapeMappingRegistry;
        FieldWrites = fieldWrites;
    }

    internal IClientFieldWrites? FieldWrites { get; }

    /// <summary>Each entity this api creates, whole; ClientEntityLifecycle runs its native inits and create handlers.</summary>
    internal event Action<EntityHandle, ComponentSet>? EntityCreated;

    public void Predict<TComponent, TValue>(
        RawEntity rawEntity, Field<TComponent, TValue> field, TValue value, string member)
        where TComponent : struct, INetworkedComponent
    {
        if (_guessedValues is not { } guessedValues)
            throw new InvalidOperationException($"'{member}' was predicted in a world that does not predict.");

        guessedValues.Guess(new EntityHandle(rawEntity, this), field, value, member);
    }

    public bool Write<TComponent, TValue>(
        RawEntity rawEntity,
        ref TComponent component,
        Field<TComponent, TValue> field,
        TValue value,
        WriteKind kind)
        where TComponent : struct, IComponent
    {
        if (!Allows(rawEntity, typeof(TComponent), kind))
            return false;

        switch (kind)
        {
            case WriteKind.Mirror when field.WasSetFromApi(component):
                return false;
            case WriteKind.Override:
                field.SetFromApi(ref component, value, rawEntity.Id);
                break;
            default:
                field.Set(ref component, value);
                break;
        }

        return true;
    }

    public bool Mirrors<TComponent, TValue>(
        RawEntity rawEntity,
        in TComponent component,
        Field<TComponent, TValue> field)
        where TComponent : struct, IComponent
        => Allows(rawEntity, typeof(TComponent), WriteKind.Mirror) && !field.WasSetFromApi(component);

    public bool Allows(RawEntity rawEntity, Type component, WriteKind kind)
    {
        // No policy means everything is allowed.
        if (PolicyOf(component) is not { } policy)
            return true;

        var entity = _store.GetEntityByRawEntity(rawEntity);

        if (kind == WriteKind.Override ? policy.CanSetFromApi(entity) : policy.ShouldGameCopyToEcs(entity))
            return true;

        if (kind == WriteKind.Override)
            _logger.LogWarning("Refused an override of {Component} on {Entity}: it is not this client's to set", component.Name, rawEntity.Id);
        else
            _logger.LogDebug("Refused a write of {Component} on {Entity}", component.Name, rawEntity.Id);

        return false;
    }

    public bool ShouldApplyToGame(RawEntity rawEntity, Type component)
        => PolicyOf(component) is not { } policy || policy.ShouldEcsCopyToGame(_store.GetEntityByRawEntity(rawEntity));

    internal ShapeMappingRegistry.Mapping<TValue, TContext>? FindMapping<TValue, TContext>(ValueAccess<TValue> access)
        => _shapeMappingRegistry.Find<TValue, TContext>(access);

    internal ShapeMappingRegistry.Mapping<TShape, TContext>? FindShapeMapping<TShape, TContext>(ShapeAccess access)
        => _shapeMappingRegistry.FindShape<TShape, TContext>(access);

    internal Collected<TAccess, TContext>? FindPullMapping<TAccess, TContext>(ValueAccess access)
#if NET
        where TAccess : allows ref struct
#endif
        => _shapeMappingRegistry.FindPull<TAccess, TContext>(access);

    internal Collected<TAccess, TContext>? FindPushMapping<TAccess, TContext>(ValueAccess access)
#if NET
        where TAccess : allows ref struct
#endif
        => _shapeMappingRegistry.FindPush<TAccess, TContext>(access);

    private IMappingDataPolicy<Entity>? PolicyOf(Type component)
    {
        if (_policies is null)
            return null;

        if (_policyOf.TryGetValue(component, out var found))
            return found;

        try
        {
            found = _policies.ForData(component);
        }
        catch (ArgumentException)
        {
            // What the directory does for a component no policy covers.
            found = null;
        }

        return _policyOf[component] = found;
    }

    public int ComponentIdOf(Type type) => SchemaTypeUtils.GetStructIndex(type);

    public ComponentRef Locate(RawEntity rawEntity, int componentId)
    {
        var nodes = _store.nodes;

        if ((uint)rawEntity.Id >= (uint)nodes.Length)
            throw new InvalidEntityException();

        ref var node = ref nodes[rawEntity.Id];

        if (!node.IsAlive(rawEntity.Revision) || _scope.IsPending(rawEntity))
            throw new InvalidEntityException();

        var heap = node.archetype.heapMap[componentId];

        return heap is null ? default : new ComponentRef(heap.ComponentArray!, node.compIndex);
    }

    /// <summary>Creates every shape, local ones too, through ArchetypeRegistry by the id its name has there.</summary>
    /// <param name="owner">Ignored. A client only ever makes entities of its own.</param>
    public RawEntity Create(Type shape, ComponentSet components, RawEntity? scope = null, PlayerId? owner = null)
    {
        // First, so an undeclared shape throws naming it and makes nothing
        var archetype = _names.GetArchetypeId(new ArchetypeName(shape.FullName!));

        // Ahead of anything being made, so a scope that is already gone takes nothing with it.
        var holder = scope is { } asked ? Resolve(asked) : (Entity?)null;

        if (Networked(components) is { } manager)
            return Created(manager.CreateNetworkedEntity(archetype, holder).Entity.RawEntity, components);

        var entity = CreateLocal(archetype);

        // Before what the shape asked runs, so a handler finds the entity where it will live.
        if (holder is { } placed)
            _store.GetEntityByRawEntity(entity).AddComponent(new InScopeComponent(placed));

        return Created(entity, components);
    }

    private INetworkedEntityManager? Networked(ComponentSet components)
    {
        if (!components.Replicated)
            return null;

        if (_networked is null)
        {
            // A shape that sends, in a session with nothing to send it over. Local is the only
            // thing left to do, and silence would look like the network dropping it.
            _logger.LogWarning(
                "{Components} is declared replicated, but this game registered no networked entity manager, "
                + "so the entity is local and no other side will hear about it.", components);

            return null;
        }

        _scope.RefuseIfInQuery("Creating an entity");
        return _networked;
    }

    private RawEntity CreateLocal(ArchetypeId archetype)
    {
        _scope.RefuseIfInQuery("Creating an entity");

        return _archetypes.CreateEntity(archetype).RawEntity;
    }

    /// <summary>Raises <see cref="EntityCreated"/> for the whole entity.</summary>
    /// <exception cref="InvalidOperationException">Nothing listens: the game did not call StartEntityLifecycle.</exception>
    private RawEntity Created(RawEntity rawEntity, ComponentSet components)
    {
        if (EntityCreated is not { } created)
            throw new InvalidOperationException(
                "Nothing runs this client's entity handlers: call StartEntityLifecycle on the container before creating an entity.");

        created(new EntityHandle(rawEntity, this), components);
        return rawEntity;
    }

    /// <summary>Friflo does not update indices unless the component is replaced whole.</summary>
    public void ReplaceIndexed<TComponent, TKey>(RawEntity rawEntity, TComponent component)
        where TComponent : struct, IIndexedComponent<TKey>
        => Resolve(rawEntity).AddComponent(component);

    public bool TryFindByIndex<TComponent, TKey>(TKey key, out RawEntity entity)
        where TComponent : struct, IIndexedComponent<TKey>
    {
        foreach (var found in _store.ComponentIndex<TComponent, TKey>()[key])
        {
            entity = found.RawEntity;
            return true;
        }

        entity = default;
        return false;
    }

    public bool TryGetScope(RawEntity entity, out RawEntity scope)
    {
        var target = Resolve(entity);

        if (target.TryGetComponent<InScopeComponent>(out var inScope))
        {
            scope = inScope.ScopeEntity.RawEntity;
            return true;
        }

        // A cell is not in its area's scope, it is under it, so the chain only continues through this.
        if (target.TryGetComponent<InParentAreaScopeComponent>(out var inArea))
        {
            scope = inArea.ParentAreaScopeEntity.RawEntity;
            return true;
        }

        scope = default;
        return false;
    }

    public EntityBuffer CollectInScope(RawEntity scope, ComponentSet components)
    {
        var target = Resolve(scope);
        var wanted = ClientComponents.Resolve(components);
        var links = target.GetIncomingLinks<InScopeComponent>();
        var buffer = EntityBuffer.Rent();

        for (var i = 0; i < links.Count; i++)
        {
            var entity = links.Entities[i];

            if (entity.Archetype.ComponentTypes.HasAll(wanted))
                buffer.Append(entity.RawEntity);
        }

        return buffer;
    }

    public bool HasComponents(RawEntity rawEntity, ComponentSet components)
        => Resolve(rawEntity).Archetype.ComponentTypes.HasAll(ClientComponents.Resolve(components));

    public bool IsAlive(RawEntity rawEntity)
        => !_scope.IsPending(rawEntity) && !_store.GetEntityByRawEntity(rawEntity).IsNull;

    public bool Delete(RawEntity rawEntity)
    {
        if (!IsAlive(rawEntity))
            return false;

        if (_scope.InQuery)
            return _scope.Mark(rawEntity);

        return DeleteNow(rawEntity);
    }

    public void EnterQuery() => _scope.Enter();

    public void LeaveQuery()
    {
        if (!_scope.Leave())
            return;

        _scope.BeginDrain();

        foreach (var rawEntity in _scope.Pending)
            DeleteNow(rawEntity);

        _scope.Clear();
    }

    /// <summary>
    /// A networked entity goes through the networked half: the other side is holding a copy and
    /// nothing else would tell it to let go.
    /// </summary>
    private bool DeleteNow(RawEntity rawEntity)
    {
        var entity = _store.GetEntityByRawEntity(rawEntity);

        if (entity.IsNull)
            return false;

        if (_networked is not null && entity.HasComponent<MetadataComponent>())
            return _networked.TryDeleteEntity(entity.Id);

        entity.DeleteEntity();
        return true;
    }

    private Entity Resolve(RawEntity rawEntity)
    {
        if (_scope.IsPending(rawEntity))
            throw new InvalidEntityException();

        var entity = _store.GetEntityByRawEntity(rawEntity);

        if (entity.IsNull)
            throw new InvalidEntityException();

        return entity;
    }
}