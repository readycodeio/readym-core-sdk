using System.Reflection;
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
/// It keeps no rule of its own: what a delete during a query means is the host's to say, for every language alike.
/// A type generated from a declared shape is known to the host by the name its <see cref="DeclaredShapeAttribute"/> carries.
/// </summary>
internal sealed unsafe class AbiEntityApi(IEcs ecs) : IServerQueries
{
    private readonly Dictionary<ComponentSet, int[]> _componentIds = new();
    private readonly Dictionary<Type, int> _idByType = new();
    private readonly Dictionary<Type, int> _shapeIdByType = new();

    // FixMe(2026-12-22-lua-poc-milestone-7f): the texts are kept by identifier for good, which holds only while the host
    // never frees a string. When it does, an identifier can come to mean another text, and this cache follows the host.
    private readonly List<string?> _texts = [];

    /// <summary>
    /// This mod's: every mod loads its own copy of this assembly, so the static is one per mod. What a
    /// <see cref="HostString"/> converts through, since a string inside a struct has no entity to go through.
    /// </summary>
    internal static AbiEntityApi? Current { get; set; }

    private static string NameOf(Type type) => type.GetCustomAttribute<DeclaredShapeAttribute>()?.Name ?? type.FullName!;

    internal string Text(uint id)
    {
        var index = (int)id;
        while (_texts.Count <= index)
            _texts.Add(null);

        return _texts[index] ??= ecs.TextOf(index);
    }

    internal uint Intern(string text) => (uint)ecs.Intern(text);

    internal void WriteIndexed(RawEntity entity, Type component, int offset, long key) => ecs.WriteIndexed(Bits(entity), ComponentIdOf(component), offset, key);

    internal void Write(RawEntity entity, Type component, nint recipe, void* value) => ecs.Write(Bits(entity), ComponentIdOf(component), recipe, (long)value);

    internal bool TryFind(Type component, int offset, long key, out EntityHandle found)
    {
        var entity = ecs.Find(ComponentIdOf(component), offset, key);
        found = new EntityHandle(Unsafe.As<long, RawEntity>(ref entity), this);
        return entity != 0;
    }

    /// <summary>Asks the host to tell a handler of entities holding the component, made or deleted.</summary>
    internal int On(string component, bool created, Action<long> handler)
    {
        var id = ecs.ComponentId(component);
        if (id < 0)
            throw new InvalidOperationException($"This server knows no component {component}.");

        return created ? ecs.OnCreated(id, handler) : ecs.OnDeleted(id, handler);
    }

    internal static NotSupportedException NotYet(string what)
        => new($"{what} is not available to SDK 2.0 mods yet: this server's host ABI does not export it.");

    public int ComponentIdOf(Type type)
    {
        if (_idByType.TryGetValue(type, out var id))
            return id;

        id = ecs.ComponentId(NameOf(type));
        if (id < 0)
            throw new InvalidOperationException($"This server knows no component {NameOf(type)}.");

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
        var address = ecs.Locate(Bits(rawEntity), componentId);
        return address != 0 ? new ComponentRef((nint)address) : default;
    }

    public bool IsAlive(RawEntity rawEntity) => ecs.IsAlive(Bits(rawEntity));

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

    public void EnterQuery() => ecs.BeginQuery();

    public void LeaveQuery() => ecs.EndQuery();

    public bool Delete(RawEntity rawEntity) => ecs.Delete(Bits(rawEntity));

    // The host creates it, its fields zero. Only a declared shape: the game's own carry scopes, owners and indexes,
    // which a create through the host does not set yet
    public RawEntity Create(Type shape, ComponentSet components, RawEntity? scope = null, PlayerId? owner = null)
    {
        if (scope is not null || owner is not null)
            throw NotYet("Creating an entity in a scope or for an owner");

        if (shape.GetCustomAttribute<DeclaredShapeAttribute>() is null)
            throw NotYet("Creating an entity of a shape no mod declared");

        if (!_shapeIdByType.TryGetValue(shape, out var id))
        {
            id = ecs.ShapeId(NameOf(shape));
            if (id < 0)
                throw new InvalidOperationException($"This server has no shape {NameOf(shape)} a mod can create entities of.");

            _shapeIdByType.Add(shape, id);
        }

        var created = ecs.Create(id);
        return Unsafe.As<long, RawEntity>(ref created);
    }

    // Over the host functions the 1.0 host answers the same questions with
    public EntityBuffer CollectScoped(Scope scope, DimensionId? dimension, ComponentSet components)
    {
        if (dimension is { } only)
        {
            var ids = ResolveIds(components);
            var buffer = EntityBuffer.Rent();
            fixed (int* componentIds = ids)
            {
                ecs.QueryInDimension(only.Value, (long)componentIds, ids.Length,
                    (entities, count) => new ReadOnlySpan<RawEntity>((void*)entities, count).CopyTo(buffer.Reserve(count)));
            }

            return buffer;
        }

        return CollectInScope(scope.Handle.RawEntity, components);
    }

    public EntityBuffer CollectInScope(RawEntity scope, ComponentSet components)
    {
        var ids = ResolveIds(components);
        var buffer = EntityBuffer.Rent();
        fixed (int* componentIds = ids)
        {
            ecs.QueryInScope(Bits(scope), (long)componentIds, ids.Length,
                (entities, count) => new ReadOnlySpan<RawEntity>((void*)entities, count).CopyTo(buffer.Reserve(count)));
        }

        return buffer;
    }

    public bool TryGetScope(RawEntity entity, out RawEntity scope)
    {
        var found = ecs.ScopeOf(Bits(entity));
        scope = Unsafe.As<long, RawEntity>(ref found);
        return found != 0;
    }

    internal void MakeResident(RawEntity entity) => ecs.MakeResident(Bits(entity));

    internal void MakeResident(RawEntity entity, FullCellId cell)
        => ecs.MakeResidentIn(Bits(entity), cell.AreaId.ToManaged(), cell.CellId.ToManaged(), cell.Dimension.Value);

    internal void EndResidency(RawEntity entity) => ecs.EndResidency(Bits(entity));

    internal bool IsResident(RawEntity entity) => ecs.IsResident(Bits(entity));

    // FixMe(2026-12-22-lua-poc-milestone-7h): the SDK's own lookup and indexed write of the game's shapes refuse. They work on
    // typed indexed components, which come to SDK 2.0 mods with the game's own shapes.
    public bool TryFindByIndex<TComponent, TKey>(TKey key, out RawEntity entity) where TComponent : struct, IIndexedComponent<TKey>
        => throw NotYet("A lookup by an indexed value");

    public void ReplaceIndexed<TComponent, TKey>(RawEntity rawEntity, TComponent component) where TComponent : struct, IIndexedComponent<TKey>
        => throw NotYet("Writing an indexed value");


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
