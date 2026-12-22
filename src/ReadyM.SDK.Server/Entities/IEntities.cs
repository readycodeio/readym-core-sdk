using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <summary>Every entity on the server: create, query, look up and delete them.</summary>
public interface IEntities : IEntitiesBase
{
    /// <summary>Create a new entity of the given archetype, in a given scope, owned by the given player.</summary>
    T Create<T>(Scope scope, PlayerId owner) where T : struct, IArchetype;

    /// <summary>Iterate over every entity of a given archetype or containting a given mixin.</summary>
    /// <typeparam name="T">Archetype or Mixin</typeparam>
    EntityQuery<T> Query<T>() where T : struct, IArchetypeQueryable;

    /// <summary>Remove an entity from the world.</summary>
    /// <returns><c>false</c> if the entity was already deleted.</returns>
    bool Delete<T>(in T shape) where T : IEntityShape, allows ref struct;

    /// <summary>
    /// Makes an entity that is in a cell a resident: it stays on the server when its cell leaves memory and comes
    /// back into the cell with it, and it is saved with the world instead of with the cell.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entity is not in a cell.</exception>
    void MakeResident<T>(in T shape) where T : IEntityShape, allows ref struct;

    /// <summary>
    /// Stands an entity in the given cell as a resident: the cell holds it while it is in memory, and it stays on the
    /// server, out of every player's sight, while it is not. An entity that was in no scope becomes the server's.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entity is in a scope that is not a cell.</exception>
    void PlaceInCell<T>(in T shape, FullCellId cellId) where T : IEntityShape, allows ref struct;

    /// <summary>
    /// Takes an entity out of every player's sight. It becomes a resident of the cell it stands in, keeps its owner
    /// and waits on the server until it is placed in a cell.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entity is neither in a cell nor a resident.</exception>
    void Hide<T>(in T shape) where T : IEntityShape, allows ref struct;

    /// <summary>Gives an entity to a player, or to the server.</summary>
    void SetOwner<T>(in T shape, PlayerId owner) where T : IEntityShape, allows ref struct;

    /// <summary>Whether an entity stays with its owner when the owner leaves the scope the entity is in.</summary>
    void SetKeepsOwner<T>(in T shape, bool keepsOwner) where T : IEntityShape, allows ref struct;

    /// <summary>Makes a resident the content of the cell it stands in again.</summary>
    /// <exception cref="InvalidOperationException">The entity is not a resident, or its cell is not in memory.</exception>
    void EndResidency<T>(in T shape) where T : IEntityShape, allows ref struct;

    /// <summary>Whether an entity is a resident.</summary>
    bool IsResident<T>(in T shape) where T : IEntityShape, allows ref struct;

    /// <summary>The cell a resident stands in, also while that cell is not in memory.</summary>
    /// <returns><c>false</c> if the entity is not a resident.</returns>
    bool TryGetResidentCell<T>(in T shape, out FullCellId cellId) where T : IEntityShape, allows ref struct;

    /// <inheritdoc cref="TryGetResidentCell{T}(in T, out FullCellId)"/>
    bool TryGetResidentCell(in EntityHandle handle, out FullCellId cellId);

    /// <inheritdoc cref="MakeResident{T}(in T)"/>
    void MakeResident(in EntityHandle handle);

    /// <inheritdoc cref="PlaceInCell{T}(in T, FullCellId)"/>
    void PlaceInCell(in EntityHandle handle, FullCellId cellId);

    /// <inheritdoc cref="Hide{T}(in T)"/>
    void Hide(in EntityHandle handle);

    /// <inheritdoc cref="SetOwner{T}(in T, PlayerId)"/>
    void SetOwner(in EntityHandle handle, PlayerId owner);

    /// <inheritdoc cref="SetKeepsOwner{T}(in T, bool)"/>
    void SetKeepsOwner(in EntityHandle handle, bool keepsOwner);

    /// <inheritdoc cref="EndResidency{T}(in T)"/>
    void EndResidency(in EntityHandle handle);

    /// <inheritdoc cref="IsResident{T}(in T)"/>
    bool IsResident(in EntityHandle handle);

    /// <summary>Iterate over every entity carrying both mixins.</summary>
    EntityQuery<T1, T2> Query<T1, T2>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin;

    /// <summary>Iterate over every entity carrying all 3 mixins.</summary>
    EntityQuery<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin;

    /// <summary>Iterate over every entity carrying all 4 mixins.</summary>
    EntityQuery<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin;

    /// <summary>Iterate over every entity carrying all 5 mixins.</summary>
    EntityQuery<T1, T2, T3, T4, T5> Query<T1, T2, T3, T4, T5>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        where T5 : struct, IArchetypeMixin;

    /// <summary>Iterate over every entity carrying all 6 mixins.</summary>
    EntityQuery<T1, T2, T3, T4, T5, T6> Query<T1, T2, T3, T4, T5, T6>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        where T5 : struct, IArchetypeMixin
        where T6 : struct, IArchetypeMixin;
}
