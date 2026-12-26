using ReadyM.Api.Multiplayer.RPC;

namespace ReadyM.SDK.Events;

internal abstract class NetworkedEventRegistryBase : INetworkedEventRegistry
{
    private abstract class Entry
    {
        public abstract bool HasHandlers { get; }

        public abstract void Accept(INetworkedEventRegistryCallback callback);
    }

    private sealed class Entry<T> : Entry where T : struct, INetworkedEvent
    {
        public INetworkedEventContract<T>? Contract;
        public readonly List<INetworkedEventHandlers<T>> Handlers = [];

        public override bool HasHandlers => Handlers.Count > 0;

        // Only entries with a contract are listed in _events
        public override void Accept(INetworkedEventRegistryCallback callback) => callback.AcceptEvent(Contract!, Handlers);
    }

    private readonly RpcSide _side;

    private readonly Dictionary<Type, Entry> _entries = [];
    private readonly List<Type> _declared = [];
    private readonly List<Entry> _events = [];

    private bool _sealed;

    protected NetworkedEventRegistryBase(IEnumerable<INetworkedEventRegistration> registrations, RpcSide side)
    {
        _side = side;

        foreach (var registration in registrations)
            registration.Register(this);

        ListEvents();
        _sealed = true;
    }

    public INetworkedEventRegistry RegisterEvent<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent
    {
        ThrowIfSealed(typeof(T));
        var entry = EntryOf<T>();

        // An assembly registered twice registers its events twice
        if (entry.Contract is not null)
            return this;

        entry.Contract = contract;
        _declared.Add(typeof(T));
        return this;
    }

    public INetworkedEventRegistry RegisterHandlers<T>(RpcSide side, INetworkedEventHandlers<T> handlers) where T : struct, INetworkedEvent
    {
        ThrowIfSealed(typeof(T));

        if (side == _side)
            EntryOf<T>().Handlers.Add(handlers);

        return this;
    }

    public void Accept(INetworkedEventRegistryCallback callback)
    {
        if (!_sealed)
            throw new InvalidOperationException($"{GetType().Name} is still being constructed, so its events cannot be read yet.");

        foreach (var entry in _events)
            entry.Accept(callback);
    }

    // An event declared by two copies of one assembly is one event, of the copy this side's handlers name
    private void ListEvents()
    {
        var indexes = new Dictionary<string, int>();

        foreach (var type in _declared)
        {
            var identity = type.FullName + ", " + type.Assembly.GetName().Name;
            var entry = _entries[type];

            if (!indexes.TryGetValue(identity, out var index))
            {
                indexes.Add(identity, _events.Count);
                _events.Add(entry);
            }
            else if (!_events[index].HasHandlers && entry.HasHandlers)
            {
                _events[index] = entry;
            }
        }
    }

    private Entry<T> EntryOf<T>() where T : struct, INetworkedEvent
    {
        if (_entries.TryGetValue(typeof(T), out var entry))
            return (Entry<T>)entry;

        var added = new Entry<T>();
        _entries.Add(typeof(T), added);
        return added;
    }

    private void ThrowIfSealed(Type networkedEvent)
    {
        if (_sealed)
            throw new InvalidOperationException(
                $"{GetType().Name} finished construction, so {networkedEvent.FullName} cannot be registered any more.");
    }
}
