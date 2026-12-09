using Friflo.Engine.ECS;
using ReadOnlyPlayers = ReadyM.Api.Helpers.ReadOnlyList<ReadyM.Api.Idents.PlayerId>;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Values;

namespace ReadyM.Api.Multiplayer.Accounting;

/// <summary>
/// One thing that still has to be sent: a kind, the players to send it to, and the fields that select which entities it
/// is about. <see cref="EntityLedgerBase.Entities"/> returns those entities. A null scope entity means the global
/// scope.
/// </summary>
internal readonly struct LedgerEntry(
    int id,
    LedgerEntryKind kind,
    Entity scope,
    NetworkId scopeNetId,
    Entity from,
    bool unsent,
    PlayerId creator,
    Entity player,
    PlayerId excludedOrigin,
    ReadOnlyPlayers players,
    ReadyM.Api.Helpers.ReadOnlyList<NetworkId> netIds)
{
    /// <summary>
    /// Identifies the entry when calling <see cref="EntityLedgerBase.Sent"/>. An id is never reused within one ledger.
    /// </summary>
    public int Id { get; } = id;

    public LedgerEntryKind Kind { get; } = kind;

    /// <summary>
    /// The scope the entities are in now. For an enter or a leave, the scope entered or left. For a delete, the scope
    /// the entities were in.
    /// </summary>
    public Entity Scope { get; } = scope;

    /// <summary>
    /// The net id of <see cref="Scope"/>, or the default net id for the global scope. Stored separately because a scope
    /// that was left may already be deleted.
    /// </summary>
    public NetworkId ScopeNetId { get; } = scopeNetId;

    /// <summary>
    /// The scope the entities were last sent in. Equal to <see cref="Scope"/> unless they moved since.
    /// </summary>
    public Entity From { get; } = from;

    /// <summary>True if the entities were created since the last send.</summary>
    public bool Unsent { get; } = unsent;

    /// <summary>
    /// For unsent entities a client created while it still saw the scope: that client, which already has them.
    /// </summary>
    public PlayerId Creator { get; } = creator;

    /// <summary>
    /// A player entity that gets an entry of its own, because the snapshot of its player scope contains it too.
    /// </summary>
    public Entity Player { get; } = player;

    /// <summary>For a create or a delete that a client made: that client, which already has the result.</summary>
    public PlayerId ExcludedOrigin { get; } = excludedOrigin;

    public ReadOnlyPlayers Players { get; } = players;

    /// <summary>
    /// For a delete, the net ids of the deleted entities. The entities themselves may already be gone.
    /// </summary>
    public ReadyM.Api.Helpers.ReadOnlyList<NetworkId> NetIds { get; } = netIds;
}
