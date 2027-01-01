namespace ReadyM.SDK.Attributes;

/// <summary>Which way an event goes between the game and the ECS of a client.</summary>
/// <remarks>A client that raises a sent event from C# has to have done it in its own game already, since that game is skipped.</remarks>
public enum Propagation
{
    /// <summary>The game reports it, and does it when C# or another player raises it.</summary>
    AllDirections,

    /// <summary>The game only reports it.</summary>
    GameToEcs,

    /// <summary>The game only does it.</summary>
    EcsToGame,

    /// <summary>The game of its <see cref="SubjectAttribute"/>'s owner reports it, and the others' games do it.</summary>
    OwnershipBased
}
