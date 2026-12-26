namespace ReadyM.SDK.Events.Registry;

internal sealed class NetworkedEventHandlerRegistry
{
    // Each event's handler sets, a List<INetworkedEventHandlers<T>> by T
    private readonly Dictionary<Type, object> _handlers = [];

    public NetworkedEventHandlerRegistry(IEnumerable<INetworkedEventHandlerRegistration> registrations)
    {
        foreach (var registration in registrations)
        {
            registration.Register(this);
        }
    }

    public void RegisterHandlers<T>(INetworkedEventHandlers<T> handlers)
        where T : struct, INetworkedEvent
    {
        if (!_handlers.TryGetValue(typeof(T), out var registered))
        {
            _handlers.Add(typeof(T), registered = new List<INetworkedEventHandlers<T>>());
        }

        ((List<INetworkedEventHandlers<T>>)registered).Add(handlers);
    }

    public IReadOnlyList<INetworkedEventHandlers<T>> GetHandlers<T>()
        where T : struct, INetworkedEvent
        => _handlers.TryGetValue(typeof(T), out var registered) ? (List<INetworkedEventHandlers<T>>)registered : [];
}
