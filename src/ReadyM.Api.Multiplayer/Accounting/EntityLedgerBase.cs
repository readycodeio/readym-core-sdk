using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using EntitySelection = (Friflo.Engine.ECS.Entity Scope, Friflo.Engine.ECS.Entity From, bool Unsent, ReadyM.Api.Idents.PlayerId Creator, Friflo.Engine.ECS.Entity Player);

namespace ReadyM.Api.Multiplayer.Accounting;

/// <summary>
/// Tracks every change to a networked entity that other machines must be told about. A change is applied to the world
/// immediately, and the ledger remembers that it still has to be sent. The sending systems read <see cref="Pending"/>,
/// send each entry and report it with <see cref="Sent"/>.
/// <para>
/// What still has to be sent about an entity is stored as marks: unsent (not sent to anyone yet), moved (now in a
/// different scope than the one it was last sent in), made by a client, and owner changed. The unsent mark is
/// <see cref="LocallyCreatedEntityTag"/> on the entity. The other marks are stored in this class, so setting them does
/// not move the entity to another archetype. All marks are cleared once every entry has been sent.
/// </para>
/// Must only be used on the ECS thread.
/// </summary>
internal abstract class EntityLedgerBase : IDisposable
{
    private readonly ArchetypeQuery<MetadataComponent> _unsent;
    private readonly Dictionary<Entity, Marks> _marks = [];
    private readonly ArchetypeQuery<MetadataComponent> _globalContent;
    private readonly EntityList _entities = new();
    private readonly EntityList _selected = new();
    private readonly List<Draft> _drafts = [];
    private readonly List<Entity> _scratch = [];

    // Marked entities grouped by their marks. Rebuilt whenever the pending entries are rebuilt.
    private readonly Dictionary<EntitySelection, List<Entity>> _groups = [];
    private readonly Stack<List<Entity>> _spareGroups = new();
    private Dictionary<EntryKey, int> _entryIds = [];
    private List<LedgerEntry> _pending = [];
    private List<List<int>> _sources = [];
    private int _nextEntryId;
    private bool _dirty;
    private bool _sending;
    private bool _marked;

    protected EntityLedgerBase(EntityStore entities, NetworkedEntityManager netEntity, ILogger logger)
    {
        _store = entities;
        NetEntity = netEntity;
        Logger = logger;
        _unsent = entities.Query<MetadataComponent>(new QueryFilter().AllTags(Tags.Get<LocallyCreatedEntityTag>()));
        _globalContent = entities.Query<MetadataComponent>(new QueryFilter()
            .WithoutAnyComponents(ComponentTypes.Get<InScopeComponent>())
            .WithoutAnyTags(Tags.Get<ScopeEntityTag>()));
        entities.OnEntityDelete += OnEntityDelete;
        netEntity.OnEntityCreated += OnEntityCreated;
    }

    private readonly EntityStore _store;

    protected NetworkedEntityManager NetEntity { get; }

    protected ILogger Logger { get; }

    /// <summary>The entries that still have to be sent.</summary>
    public ReadyM.Api.Helpers.ReadOnlyList<LedgerEntry> Pending
    {
        get
        {
            Refresh();
            return new ReadyM.Api.Helpers.ReadOnlyList<LedgerEntry>(_pending);
        }
    }

    /// <summary>True when there is nothing left to send: no pending entries and no marked entities.</summary>
    public bool IsSettled
    {
        get
        {
            Refresh();
            return _pending.Count == 0 && !_marked;
        }
    }

    public void Dispose()
    {
        _store.OnEntityDelete -= OnEntityDelete;
        NetEntity.OnEntityCreated -= OnEntityCreated;
    }

    /// <summary>
    /// The entities an entry refers to. For a snapshot (<see cref="LedgerEntryKind.EnterScope"/>) that is every entity
    /// in the scope. For a create, scope change or owner change it is the marked entities the entry selects. For a
    /// leave or a delete the list is empty. The returned list is reused and is only valid until the next call.
    /// </summary>
    public EntityList Entities(in LedgerEntry entry)
    {
        Refresh();
        _entities.Clear();
        switch (entry.Kind)
        {
            case LedgerEntryKind.EnterScope when entry.Scope == default:
                foreach (var entity in _globalContent.Entities)
                    Add(_entities, entity);
                break;

            case LedgerEntryKind.EnterScope:
                foreach (var link in entry.Scope.GetIncomingLinks<InScopeComponent>())
                    Add(_entities, link.Entity);
                break;

            case LedgerEntryKind.Create:
            case LedgerEntryKind.ScopeChange:
            case LedgerEntryKind.OwnerChange:
                AddSelected(_entities, (entry.Scope, entry.From, entry.Unsent, entry.Creator, entry.Player), entry.Kind == LedgerEntryKind.OwnerChange);
                break;
        }

        return _entities;
    }

    /// <summary>Records that the entry was sent to its players. Throws if the entry is not pending.</summary>
    public void Sent(in LedgerEntry entry)
    {
        Refresh();
        var index = -1;
        for (var i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].Id == entry.Id)
                index = i;
        }

        if (index < 0)
            throw new InvalidOperationException($"Ledger entry {entry.Id} ({entry.Kind}) is not pending: it was sent already, or is out of date");

        _sending = true;
        foreach (var source in _sources[index])
            OnSent(_pending[index], source);

        // Sending a snapshot or a leave changes which players have which entities, so the pending entries are rebuilt.
        // After any other kind of entry the remaining entries stay as they are until all of them are sent. The round
        // ends when a rebuild finds nothing left to send.
        var membership = entry.Kind is LedgerEntryKind.EnterScope or LedgerEntryKind.LeaveScope;
        _pending.RemoveAt(index);
        _sources.RemoveAt(index);
        _dirty |= membership || _pending.Count == 0;
    }

    /// <summary>True if the entity has any mark: unsent, moved, made by a client, or owner changed.</summary>
    public bool IsMarked(Entity entity)
        => entity.Tags.Has<LocallyCreatedEntityTag>() || _marks.ContainsKey(entity);

    /// <summary>The scope entity the entity is in. A null entity means the global scope.</summary>
    public Entity ScopeOf(Entity entity)
        => entity.TryGetComponent<InScopeComponent>(out var inScope) ? inScope.ScopeEntity : default;

    /// <summary>True if the player sees the scope. A null scope entity means the global scope.</summary>
    public abstract bool Sees(PlayerId player, Entity scope);

    /// <summary>Adds everything that currently has to be sent, by calling <see cref="Owe"/>.</summary>
    protected abstract void Collect();

    /// <summary>
    /// Called after a pending entry was sent, once for each source passed to <see cref="Owe"/> for it. Several
    /// <see cref="Owe"/> calls that select the same entities for the same players are merged into one entry, so one
    /// entry can have several sources.
    /// </summary>
    protected abstract void OnSent(in LedgerEntry entry, int source);

    /// <summary>
    /// Called when a networked entity is about to be deleted, by anyone. The entity can still be read.
    /// </summary>
    protected abstract void OnDeleted(Entity entity);

    /// <summary>
    /// True if an unsent entity must not be sent yet. No entry is added for it, and it keeps its unsent mark when a
    /// round ends.
    /// </summary>
    protected virtual bool IsHeldBack(Entity entity) => false;

    /// <summary>Called when every entry has been sent. Subclasses clear their per-round state here.</summary>
    protected virtual void OnCommit()
    {
    }

    /// <summary>
    /// Must be called before every change. It throws if some entries of the current round were already sent while
    /// others are still pending, because the entries already sent would not include the change.
    /// </summary>
    protected void Changing()
    {
        if (_sending)
            Refresh();
        if (_sending)
            throw new InvalidOperationException("The entity ledger takes changes only before its entries are sent, or once all are");

        _dirty = true;
    }

    /// <summary>
    /// Adds a pending entry. The ledger takes ownership of the players list. <paramref name="source"/> is an index
    /// chosen by the subclass and is passed back to <see cref="OnSent"/> when the entry is sent.
    /// </summary>
    protected void Owe(LedgerEntryKind kind, in EntitySelection selection, NetworkId scopeNetId, PlayerId excludedOrigin,
        List<PlayerId> players, List<NetworkId>? netIds, int source = -1)
        => _drafts.Add(new Draft(kind, selection, scopeNetId, excludedOrigin, players, netIds, source));

    /// <summary>
    /// Builds the selection an entity belongs to from its marks: its scope, the scope it was last sent in, whether it
    /// is unsent, and which client made it.
    /// </summary>
    protected EntitySelection SelectionOf(Entity entity)
    {
        var scope = ScopeOf(entity);
        _marks.TryGetValue(entity, out var marks);
        var from = marks.Moved ? marks.LastSentIn : scope;
        var creator = marks.HasCreator ? marks.Creator : PlayerId.Server;
        return (scope, from, entity.Tags.Has<LocallyCreatedEntityTag>(), creator, PlayerOf(entity));
    }

    /// <summary>
    /// The entities a selection picks. The returned list is reused and is only valid until the next call.
    /// </summary>
    protected EntityList Selected(in EntitySelection selection)
    {
        _selected.Clear();
        AddSelected(_selected, selection, false);
        return _selected;
    }

    /// <summary>
    /// True if a client created the entity while it still saw the entity's scope, and the entity has not been sent on
    /// yet. That client already has the entity.
    /// </summary>
    protected bool IsHeldByCreator(Entity entity)
        => _marks.TryGetValue(entity, out var marks) && marks.HasCreator;

    /// <summary>True if the entity's owner changed since it was last sent.</summary>
    protected bool IsOwnerChanged(Entity entity)
        => _marks.TryGetValue(entity, out var marks) && marks.OwnerChanged;

    /// <summary>Returns the entity itself if it needs an entry of its own, otherwise a null entity.</summary>
    protected virtual Entity PlayerOf(Entity entity)
        => default;

    /// <summary>
    /// Groups every marked entity by its selection. Each entity appears once. Used by <see cref="Collect"/>.
    /// </summary>
    protected Dictionary<EntitySelection, List<Entity>> MarkedGroups()
    {
        foreach (var group in _groups.Values)
        {
            group.Clear();
            _spareGroups.Push(group);
        }

        _groups.Clear();
        foreach (var entity in _unsent.Entities)
            AddToGroup(entity);
        foreach (var marked in _marks)
        {
            if ((marked.Value.Moved || marked.Value.OwnerChanged) && !marked.Key.Tags.Has<LocallyCreatedEntityTag>())
                AddToGroup(marked.Key);
        }

        return _groups;
    }

    private void AddToGroup(Entity entity)
    {
        var selection = SelectionOf(entity);
        if (!_groups.TryGetValue(selection, out var group))
            _groups.Add(selection, group = _spareGroups.Count > 0 ? _spareGroups.Pop() : []);
        group.Add(entity);
    }

    protected void MarkUnsent(Entity entity, PlayerId holder)
    {
        if (!entity.Tags.Has<LocallyCreatedEntityTag>())
            entity.AddTag<LocallyCreatedEntityTag>();
        if (holder != PlayerId.Server)
        {
            _marks.TryGetValue(entity, out var marks);
            marks.HasCreator = true;
            marks.Creator = holder;
            _marks[entity] = marks;
        }

        _marked = true;
    }

    protected void MarkOwnerChanged(Entity entity)
    {
        _marks.TryGetValue(entity, out var marks);
        marks.OwnerChanged = true;
        _marks[entity] = marks;
        _marked = true;
    }

    /// <summary>
    /// Moves an entity to another scope. If some player has the entity in its old scope, the old scope is remembered so
    /// that player can be told about the move.
    /// </summary>
    protected void MoveMarked(Entity entity, Entity scope)
    {
        _marks.TryGetValue(entity, out var marks);
        var heldAsSent = !entity.Tags.Has<LocallyCreatedEntityTag>() || marks.HasCreator;
        if (heldAsSent && !marks.Moved)
        {
            marks.Moved = true;
            marks.LastSentIn = ScopeOf(entity);
            _marked = true;
        }

        PutInScope(entity, scope);

        // The entity is back in the scope it was last sent in, so nothing changed for the players that have it.
        if (marks.Moved && marks.LastSentIn == scope)
        {
            marks.Moved = false;
            marks.LastSentIn = default;
        }

        if (marks.IsEmpty)
            _marks.Remove(entity);
        else
            _marks[entity] = marks;
    }

    /// <summary>
    /// Deletes every entity in a scope, and recursively every entity inside those. The scope entity itself is kept.
    /// </summary>
    protected static void DeleteContents(Entity scope)
    {
        var contents = new List<Entity>();
        foreach (var link in scope.GetIncomingLinks<InScopeComponent>())
            contents.Add(link.Entity);

        foreach (var entity in contents)
        {
            if (entity.IsNull)
                continue;

            DeleteContents(entity);
            entity.DeleteEntity();
        }
    }

    /// <summary>Puts an entity in a scope. A null scope entity means the global scope.</summary>
    protected static void PutInScope(Entity entity, Entity scope)
    {
        if (scope == default)
        {
            if (entity.HasComponent<InScopeComponent>())
                entity.RemoveComponent<InScopeComponent>();
        }
        else if (!entity.TryGetComponent<InScopeComponent>(out var inScope) || inScope.ScopeEntity != scope)
        {
            entity.AddComponent(new InScopeComponent(scope));
        }
    }

    protected static NetworkId NetIdOf(Entity entity)
        => entity == default || entity.IsNull ? default : entity.GetComponent<MetadataComponent>().NetId;

    /// <summary>Adds the marked entities that a selection picks to the list.</summary>
    private void AddSelected(EntityList list, in EntitySelection selection, bool ownerChangedOnly)
    {
        if (!_groups.TryGetValue(selection, out var group))
            return;

        foreach (var entity in group)
        {
            if (!ownerChangedOnly || IsOwnerChanged(entity))
                Add(list, entity);
        }
    }

    private static void Add(EntityList list, Entity entity)
    {
        if (list.Count == 0)
            list.SetStore(entity.Store);
        list.Add(entity);
    }

    // The entity manager already put LocallyCreatedEntityTag on the new entity, so only the flags are set here.
    private void OnEntityCreated(Entity entity)
    {
        Changing();
        _marked = true;
    }

    private void OnEntityDelete(EntityDelete evt)
    {
        if (!evt.Entity.HasComponent<MetadataComponent>())
            return;

        Changing();
        OnDeleted(evt.Entity);
        _marks.Remove(evt.Entity);
    }

    /// <summary>Rebuilds the pending entries if anything changed. An entry that is unchanged keeps its id.</summary>
    private void Refresh()
    {
        if (!_dirty)
            return;

        _dirty = false;
        _drafts.Clear();
        Collect();

        var ids = new Dictionary<EntryKey, int>();
        var positions = new Dictionary<EntryKey, int>();
        var pending = new List<LedgerEntry>(_drafts.Count);
        var sources = new List<List<int>>(_drafts.Count);
        var netIdLists = new List<List<NetworkId>?>(_drafts.Count);
        foreach (var draft in _drafts)
        {
            var key = new EntryKey(draft.Kind, draft.Selection, draft.ExcludedOrigin, PlayerSet.Of(draft.Players));
            if (positions.TryGetValue(key, out var at))
            {
                // Deletes for the same players under the same scope are merged into one entry.
                netIdLists[at]!.AddRange(draft.NetIds ?? []);
                sources[at].Add(draft.Source);
                continue;
            }

            if (!_entryIds.TryGetValue(key, out var id))
                id = ++_nextEntryId;
            ids[key] = id;
            positions[key] = pending.Count;

            var s = draft.Selection;
            var netIds = draft.NetIds is null ? null : new List<NetworkId>(draft.NetIds);
            pending.Add(new LedgerEntry(id, draft.Kind, s.Scope, draft.ScopeNetId, s.From, s.Unsent, s.Creator, s.Player,
                draft.ExcludedOrigin, new ReadyM.Api.Helpers.ReadOnlyList<PlayerId>(draft.Players),
                netIds is null ? ReadyM.Api.Helpers.ReadOnlyList<NetworkId>.Empty : new ReadyM.Api.Helpers.ReadOnlyList<NetworkId>(netIds)));
            sources.Add([draft.Source]);
            netIdLists.Add(netIds);
        }

        _drafts.Clear();
        _entryIds = ids;
        _pending = pending;
        _sources = sources;

        if (pending.Count == 0)
            Commit();
    }

    /// <summary>
    /// Called when nothing is pending. Clears every mark, except the unsent mark of entities that are held back.
    /// </summary>
    private void Commit()
    {
        if (_marked)
        {
            _scratch.Clear();
            _marked = false;
            foreach (var entity in _unsent.Entities)
            {
                if (IsHeldBack(entity))
                    _marked = true;
                else
                    _scratch.Add(entity);
            }

            foreach (var entity in _scratch)
                entity.RemoveTag<LocallyCreatedEntityTag>();

            _scratch.Clear();
            _marks.Clear();
        }

        _entryIds.Clear();
        _sending = false;
        OnCommit();
    }

    /// <summary>What changed about one entity since it was last sent, other than being unsent.</summary>
    private struct Marks
    {
        /// <summary>
        /// True if it moved to another scope since it was last sent. <see cref="LastSentIn"/> is the old scope.
        /// </summary>
        public bool Moved;

        /// <summary>
        /// The scope it was last sent in. A null entity means the global scope. This scope may have been deleted since.
        /// </summary>
        public Entity LastSentIn;

        /// <summary>
        /// True if a client created it while it still saw the scope, and it has not been sent on yet.
        /// <see cref="Creator"/> is that client and already has the entity.
        /// </summary>
        public bool HasCreator;

        public PlayerId Creator;

        public bool OwnerChanged;

        public readonly bool IsEmpty => !Moved && !HasCreator && !OwnerChanged;
    }

    private readonly struct EntryKey(LedgerEntryKind kind, EntitySelection selection, PlayerId excludedOrigin, PlayerSet players)
        : IEquatable<EntryKey>
    {
        private readonly LedgerEntryKind _kind = kind;
        private readonly EntitySelection _selection = selection;
        private readonly PlayerId _excludedOrigin = excludedOrigin;
        private readonly PlayerSet _players = players;

        public bool Equals(EntryKey other)
            => _kind == other._kind && _selection == other._selection && _excludedOrigin == other._excludedOrigin
               && _players.Equals(other._players);

        public override bool Equals(object? obj)
            => obj is EntryKey other && Equals(other);

        public override int GetHashCode()
            => ((int)_kind * 31 + _selection.GetHashCode()) * 31 + _players.GetHashCode();
    }

    private readonly struct Draft(LedgerEntryKind kind, EntitySelection selection, NetworkId scopeNetId, PlayerId excludedOrigin,
        List<PlayerId> players, List<NetworkId>? netIds, int source)
    {
        public int Source { get; } = source;

        public LedgerEntryKind Kind { get; } = kind;

        public EntitySelection Selection { get; } = selection;

        public NetworkId ScopeNetId { get; } = scopeNetId;

        public PlayerId ExcludedOrigin { get; } = excludedOrigin;

        public List<PlayerId> Players { get; } = players;

        public List<NetworkId>? NetIds { get; } = netIds;
    }
}
