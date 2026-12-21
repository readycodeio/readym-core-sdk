using System;
using System.ComponentModel;
using Friflo.Engine.ECS;
using ReadyM.Api.Idents;

namespace ReadyM.Api.ECS.Worlds;

/// <summary>Handles <see cref="IArchetypeRegistry.EntityCreated"/>.</summary>
/// <param name="entity">The entity just created.</param>
/// <param name="local">False for an entity that was created elsewhere and was replicated here.</param>
public delegate void EntityCreatedHandler(RawEntity entity, bool local);

/// <summary>Handles <see cref="IArchetypeRegistry.EntityDeleting"/>.</summary>
/// <param name="entity">The entity about to be deleted.</param>
public delegate void EntityDeletingHandler(RawEntity entity);

/// <summary>
/// What a registration writes its archetypes to. Write-only: no archetype has an id while registrations run.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IArchetypeRegistry
{
    /// <summary>
    /// Registers a new entity archetype with the configured components.
    /// </summary>
    /// <param name="name">
    /// The stable name of the archetype, unique across the registry. Saves hold it: renaming an archetype makes older
    /// saves of its entities unloadable. Mods should namespace their names, e.g. with <see cref="ArchetypeName.Of{TShape}"/>.
    /// </param>
    /// <param name="builder">The archetype builder with the configured components.</param>
    void RegisterArchetype(ArchetypeName name, ArchetypeBuilder builder);

    /// <summary>
    /// Runs the callback on the archetype's builder when the registry seals, whether the archetype registers before or
    /// after this call.
    /// </summary>
    /// <param name="name">The name of the archetype to modify.</param>
    /// <param name="callback">Adds to the archetype's builder; runs once.</param>
    void ModifyArchetype(ArchetypeName name, Action<ArchetypeBuilder> callback);

    internal void RegisterFilter(IArchetypeBuilderCallback filter);

    /// <summary>Raised on the ECS thread for each entity created, after its archetype's own native init.</summary>
    event EntityCreatedHandler EntityCreated;

    /// <summary>Raised on the ECS thread before each entity is deleted.</summary>
    event EntityDeletingHandler EntityDeleting;
}
