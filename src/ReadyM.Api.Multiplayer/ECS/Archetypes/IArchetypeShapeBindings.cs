using System.Collections.Generic;
using ReadyM.Api.Idents;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

/// <summary>
/// What an SDK shape creates entities of, e.g. ("OblivionMP.SDK.Common.Archetypes.MainCharacter", the main character's
/// name).
/// </summary>
internal interface IArchetypeShapeBindings
{
    IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings { get; }
}
