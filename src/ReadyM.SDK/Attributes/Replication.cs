namespace ReadyM.SDK.Attributes;

/// <summary>
/// Whether something is sent to the other players, and if so, who may change or raise it. One list for archetypes, mixins
/// and game events.
/// </summary>
public enum Replication
{
    /// <summary>Not sent: values stay on the half that wrote them, and a game event is local to the one that raised it.</summary>
    /// <example>A map marker each client keeps for itself.</example>
    None,

    /// <summary>Any client, and the server. On a shape a client writes its own copy, and the server takes only the owner's change.</summary>
    Anyone,

    /// <summary>Only the server sets or raises it. A client reads it and applies it to the game state.</summary>
    /// <remarks>
    /// Use it for server-side configuration replicated to players, or data that cannot be trusted to be sent by the
    /// clients (e.g. for cheating prevention).
    /// </remarks>
    /// <example>Custom rule flags that prohibit using certain abilities.</example>
    ServerAuthoritative,

    /// <summary>Whoever owns the entity, on a game event its <see cref="SubjectAttribute"/>, and the server. The rest read it.</summary>
    /// <example>Player HP, inventory, etc. Use in mods that trust the clients.</example>
    OwnershipBased,

    /// <summary>The master client of the one area or cell a game event names, and the server. Not supported on archetypes and mixins.</summary>
    MasterClientBased,

    /// <summary>The same as <see cref="Anyone"/>.</summary>
    [Obsolete("Use Anyone.")]
    Both = Anyone
}
