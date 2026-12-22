using ReadyM.Abi.Server;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;

namespace ReadyM.SDK.Server.Entities;

/// <summary>IEntities for an SDK 2.0 mod, over the host ABI. Queries, creates and deletes work; the rest refuses until it is ported.</summary>
internal sealed class AbiEntities : IEntities
{
    private readonly AbiEntityApi _api;

    public AbiEntities(IEcs ecs)
    {
        _api = new AbiEntityApi(ecs);
        AbiEntityApi.Current = _api;
    }

    public T Create<T>() where T : struct, IArchetype => new() { Handle = new EntityHandle(_api.Create(typeof(T), default(T).Components), _api) };

    public EntityQuery<T> Query<T>() where T : struct, IArchetypeQueryable => new(_api);

    public World World
    {
        get
        {
            foreach (var world in Query<World>())
                return world;

            throw new InvalidEntityException("World entity has not yet been created.");
        }
    }

    public EntityQuery<T1, T2> Query<T1, T2>() where T1 : struct, IArchetypeQueryable where T2 : struct, IArchetypeMixin => new(_api);

    public EntityQuery<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : struct, IArchetypeQueryable where T2 : struct, IArchetypeMixin where T3 : struct, IArchetypeMixin => new(_api);

    public EntityQuery<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
        where T1 : struct, IArchetypeQueryable where T2 : struct, IArchetypeMixin where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin => new(_api);

    public EntityQuery<T1, T2, T3, T4, T5> Query<T1, T2, T3, T4, T5>()
        where T1 : struct, IArchetypeQueryable where T2 : struct, IArchetypeMixin where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin where T5 : struct, IArchetypeMixin => new(_api);

    public EntityQuery<T1, T2, T3, T4, T5, T6> Query<T1, T2, T3, T4, T5, T6>()
        where T1 : struct, IArchetypeQueryable where T2 : struct, IArchetypeMixin where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin where T5 : struct, IArchetypeMixin where T6 : struct, IArchetypeMixin => new(_api);

    public bool Delete<T>(in T shape) where T : IEntityShape, allows ref struct => _api.Delete(shape.Handle.RawEntity);

    // FixMe(2026-12-22-lua-poc-milestone-9): creating in a scope or for an owner refuses. It waits on ownership, which comes
    // with replication, and on exported shapes being saved.
    public T Create<T>(Scope scope) where T : struct, IArchetype => throw AbiEntityApi.NotYet("Creating an entity in a scope");
    public T Create<T>(Scope scope, PlayerId owner) where T : struct, IArchetype => throw AbiEntityApi.NotYet("Creating an entity in a scope");

    // An exported shape is found through the lookup generated on it, one per indexed field: Chest.TryFindBySerial
    // FixMe(2026-12-22-lua-poc-milestone-7c): the SDK's own lookup refuses. It is for the game's shapes, ported with them.
    public bool TryLookup<T, TKey>(TKey key, out T shape) where T : struct, IArchetypeQueryable, IIndexed<TKey>
        => throw AbiEntityApi.NotYet("A lookup of one of the game's own shapes by an indexed value");

    public bool TryGetScope<TShape, TScope>(in TShape shape, out TScope scope)
        where TShape : struct, IEntityShape, allows ref struct
        where TScope : struct, IArchetypeQueryable, IScope => ScopeLookup.TryFind(_api, shape.Handle, out scope);

    public bool TryGetScope<TScope>(in EntityHandle handle, out TScope scope)
        where TScope : struct, IArchetypeQueryable, IScope => ScopeLookup.TryFind(_api, handle, out scope);

    public void MakeResident<T>(in T shape) where T : IEntityShape, allows ref struct => _api.MakeResident(shape.Handle.RawEntity);
    public void EndResidency<T>(in T shape) where T : IEntityShape, allows ref struct => _api.EndResidency(shape.Handle.RawEntity);
    public bool IsResident<T>(in T shape) where T : IEntityShape, allows ref struct => _api.IsResident(shape.Handle.RawEntity);
    public void MakeResident(in EntityHandle handle) => _api.MakeResident(handle.RawEntity);
    public void EndResidency(in EntityHandle handle) => _api.EndResidency(handle.RawEntity);
    public bool IsResident(in EntityHandle handle) => _api.IsResident(handle.RawEntity);

    // FixMe(2026-12-22-lua-poc-milestone-8): a cell named by its id is a struct of inline texts, which the host ABI cannot
    // carry. It comes with the kinds the services need.
    public void MakeResident<T>(in T shape, FullCellId cellId) where T : IEntityShape, allows ref struct => throw AbiEntityApi.NotYet("Making an entity a resident of a cell named by its id");
    public void MakeResident(in EntityHandle handle, FullCellId cellId) => throw AbiEntityApi.NotYet("Making an entity a resident of a cell named by its id");
}
