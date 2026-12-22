using Friflo.Engine.ECS;
using ReadyM.Api.Idents;

namespace ReadyM.Api.Multiplayer.ECS.Components;

/// <summary>
/// The character a connected player plays, <c>default</c> while it has none. Server-only and never saved: the
/// <see cref="CharacterListComponent"/> keeps the last selected one across sessions.
/// </summary>
internal struct CurrentCharacterComponent : IComponent
{
    public CharacterId Character { get; set; }
}
