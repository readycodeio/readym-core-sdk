using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using ReadyM.Abi.Server;
using ReadyM.Api.Idents;
using ReadyM.Api.Mapping.Data;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;
using IComponent = Friflo.Engine.ECS.IComponent;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// The SDK's entity API over the host's internal ECS exports: the counterpart of <see cref="ServerEntityApi"/> over the
/// 1.0 host pointers. It reads components the relay owns, whose memory does not move; a mod-owned one is refused.
/// </summary>
internal sealed unsafe class AbiEntityApi(IEcs ecs) : IServerQueries
{
    private readonly Dictionary<ComponentSet, int[]> _componentIds = new();
    private readonly Dictionary<Type, int> _idByType = new();
    private QueryScope _scope = new();

    internal static NotSupportedException NotYet(string what)
        => new($"{what} is not available to SDK 2.0 mods yet: this server's host ABI exports queries and reads only.");

    public int ComponentIdOf(Type type)
    {
        if (_idByType.TryGetValue(type, out var id))
            return id;

        id = ecs.ComponentId(type.FullName!);
        if (id < 0)
            throw new InvalidOperationException($"This server knows no component {type.FullName}.");

        _idByType.Add(type, id);
        return id;
    }

    EntityHandle IChunkSource.Prototype => new(default, this);

    // One host call per query and one callback per archetype: the identities are copied, the columns are addresses
    ChunkBuffer IChunkSource.Collect(ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = ChunkBuffer.Rent(ids.Length);
        var types = components.Types;

        fixed (int* componentIds = ids)
        {
            ecs.Query((long)componentIds, ids.Length, (entities, count, columns) =>
            {
                var slots = buffer.Append((nint)entities, count);
                var column = (ChunkComponent*)columns;
                for (var i = 0; i < slots.Length; i++)
                {
                    if (column[i].Data == IntPtr.Zero)
                        throw new NotSupportedException($"{types[i].FullName} is a mod's own component, which SDK 2.0 mods cannot query yet.");
                    slots[i] = new ChunkSlot(column[i].Data, column[i].Stride);
                }
            });
        }

        return buffer;
    }

    public EntityBuffer CollectMatching(ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = EntityBuffer.Rent();

        fixed (int* componentIds = ids)
        {
            ecs.Query((long)componentIds, ids.Length,
                (entities, count, _) => new ReadOnlySpan<RawEntity>((void*)entities, count).CopyTo(buffer.Reserve(count)));
        }

        return buffer;
    }

    public ComponentRef Locate(RawEntity rawEntity, int componentId)
    {
        if (_scope.IsPending(rawEntity))
            throw new InvalidEntityException($"Entity {rawEntity.Id} was deleted by the running query.");

        var address = ecs.Locate(Bits(rawEntity), componentId);
        return address != 0 ? new ComponentRef((nint)address) : default;
    }

    public bool IsAlive(RawEntity rawEntity) => !_scope.IsPending(rawEntity) && ecs.IsAlive(Bits(rawEntity));

    public bool HasComponents(RawEntity rawEntity, ComponentSet components)
    {
        if (!IsAlive(rawEntity))
            throw new InvalidEntityException($"Entity {rawEntity.Id} is gone.");

        if (components.Types.Length == 0)
            return true;

        foreach (var componentId in ResolveIds(components))
        {
            if (ecs.Locate(Bits(rawEntity), componentId) == 0)
                return false;
        }

        return true;
    }

    // As ServerEntityApi: on the server a mirror always applies, and a write is the field's own generated setter
    public bool Mirrors<TComponent, TValue>(RawEntity rawEntity, in TComponent component, Field<TComponent, TValue> field)
        where TComponent : struct, IComponent
        => true;

    public bool Write<TComponent, TValue>(RawEntity rawEntity, ref TComponent component, Field<TComponent, TValue> field, TValue value, WriteKind kind)
        where TComponent : struct, IComponent
    {
        field.SetFromApi(ref component, value, rawEntity.Id);
        return true;
    }

    public void EnterQuery() => _scope.Enter();

    // Nothing is ever pending: Delete refuses until the host exports it
    public void LeaveQuery() => _scope.Leave();

    // FixMe(2026-12-21-lua-poc-milestone-5): everything below refuses. Each is ported with the host function it needs.
    public EntityBuffer CollectScoped(Scope scope, DimensionId? dimension, ComponentSet components) => throw NotYet("A query in a scope or a dimension");
    public EntityBuffer CollectInScope(RawEntity scope, ComponentSet components) => throw NotYet("A query in a scope");
    public bool TryGetScope(RawEntity entity, out RawEntity scope) => throw NotYet("An entity's scope");

    public bool TryFindByIndex<TComponent, TKey>(TKey key, out RawEntity entity) where TComponent : struct, IIndexedComponent<TKey>
        => throw NotYet("A lookup by an indexed value");

    public void ReplaceIndexed<TComponent, TKey>(RawEntity rawEntity, TComponent component) where TComponent : struct, IIndexedComponent<TKey>
        => throw NotYet("Writing an indexed value");

    public RawEntity Create(Type shape, ComponentSet components, RawEntity? scope = null, PlayerId? owner = null) => throw NotYet("Creating an entity");
    public bool Delete(RawEntity rawEntity) => throw NotYet("Deleting an entity");

    private static long Bits(RawEntity entity) => Unsafe.As<RawEntity, long>(ref entity);

    private int[] ResolveIds(ComponentSet components)
    {
        if (_componentIds.TryGetValue(components, out var ids))
            return ids;

        if (components.Types.Length == 0)
            throw new NotSupportedException(
                "An archetype with no components cannot be queried on the server: its identity there is its component set.");

        ids = new int[components.Types.Length];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = ComponentIdOf(components.Types[i]);

        _componentIds.Add(components, ids);
        return ids;
    }
}
