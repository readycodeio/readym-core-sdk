using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.SDK.Events.Registry;

internal abstract class NetworkedEventRegistryBase
{
    private readonly List<Action<INetworkedEventRegistryCallback>> _acceptCallbacks = [];

    private readonly HashSet<Type> _registeredTypes = [];
    private readonly Dictionary<RelayMessageCode, string> _registeredModEvents = [];

    private bool _sealed;

    protected NetworkedEventRegistryBase(IEnumerable<INetworkedEventRegistration> registrations)
    {
        var registry = (INetworkedEventRegistry)this;
        foreach (var registration in registrations)
        {
            registration.Register(registry);
        }

        _sealed = true;
    }

    public void Accept(INetworkedEventRegistryCallback callback)
    {
        ThrowIfNotSealed("its events");

        foreach (var accept in _acceptCallbacks)
        {
            accept(callback);
        }
    }

    protected INetworkedEventRegistry RegisterEventImpl<T>(INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent
    {
        ThrowIfSealed(typeof(T).Name);

        if (!_registeredTypes.Add(typeof(T)))
        {
            throw new InvalidOperationException($"{typeof(T).FullName} is already registered on {GetType().Name}.");
        }

        _acceptCallbacks.Add(callback => callback.AcceptEvent((INetworkedEventRegistry)this, contract));
        return (INetworkedEventRegistry)this;
    }

    protected INetworkedEventRegistry RegisterModEventImpl(RelayMessageCode code, string name)
    {
        ThrowIfSealed(name);

        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException(
                "A mod event must be registered under its name. It has no managed type, so the name is all that identifies it.",
                nameof(name));
        }

        if (!_registeredModEvents.TryAdd(code, name))
        {
            throw new InvalidOperationException(
                $"Mod events {_registeredModEvents[code]} and {name} are both registered on {GetType().Name} under code {(ushort)code}.");
        }

        _acceptCallbacks.Add(callback => callback.AcceptModEvent((INetworkedEventRegistry)this, code, name));
        return (INetworkedEventRegistry)this;
    }

    private void ThrowIfSealed(string what)
    {
        if (_sealed)
        {
            throw new InvalidOperationException($"{GetType().Name} finished construction, so {what} cannot be registered any more.");
        }
    }

    private void ThrowIfNotSealed(string what)
    {
        if (!_sealed)
        {
            throw new InvalidOperationException($"{GetType().Name} is still being constructed, so {what} cannot be read yet.");
        }
    }
}
