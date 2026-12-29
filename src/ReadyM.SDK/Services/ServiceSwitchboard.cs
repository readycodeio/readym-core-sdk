using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Services;

/// <summary>
/// The IServices a mod resolves, on the managed mod side and on a client: what mods asked to switch since the last
/// switch phase, and what is switched off now. It depends on nothing but the logger and calls nothing; ModSystemUpdates'
/// switch phase applies the requests.
/// </summary>
/// <remarks>Game thread: mods request from their services and handlers, and the switch phase runs on the same thread.</remarks>
internal sealed class ServiceSwitchboard(ILogger logger) : IServices
{
    // Applied: the services switched off now
    private readonly HashSet<ServiceKey> _off = [];

    // Requested, in request order
    private readonly List<ServiceKey> _toEnable = [];
    private readonly List<ServiceKey> _toDisable = [];

    public void Enable<TService>() where TService : class, IService => Request(ServiceKey.Of(typeof(TService)), on: true);

    public void Disable<TService>() where TService : class, IService => Request(ServiceKey.Of(typeof(TService)), on: false);

    /// <summary>The applied state, which changes only in the switch phase.</summary>
    public bool IsEnabled<TService>() where TService : class, IService => !_off.Contains(ServiceKey.Of(typeof(TService)));

    /// <summary>Takes the oldest enable request, including one made while the switch phase runs, and marks it applied.</summary>
    internal bool TryTakeEnable(out ServiceKey service)
    {
        if (!TryTake(_toEnable, out service))
            return false;

        _off.Remove(service);
        return true;
    }

    /// <summary>Takes the oldest disable request, including one made while the switch phase runs, and marks it applied.</summary>
    internal bool TryTakeDisable(out ServiceKey service)
    {
        if (!TryTake(_toDisable, out service))
            return false;

        _off.Add(service);
        return true;
    }

    internal bool IsEnabled(ServiceKey key) => !_off.Contains(key);

    internal void Forget(ServiceKey key)
    {
        _toEnable.Remove(key);
        _toDisable.Remove(key);
        _off.Remove(key);
    }

    // A request opposite to a pending one cancels it; asking for the state a service is already in, counting a pending
    // request, warns and does nothing
    internal void Request(ServiceKey service, bool on)
    {
        var opposite = on ? _toDisable : _toEnable;

        if (opposite.Remove(service))
            return;

        var pending = on ? _toEnable : _toDisable;

        // Saying it twice is one mod disagreeing with another, or with itself: worth seeing, not worth bringing the
        // game down over
        if (pending.Contains(service) || !_off.Contains(service) == on)
        {
            logger.LogWarning("{Service} is already {State}, so nothing was done.", service.Name, on ? "enabled" : "disabled");
            return;
        }

        pending.Add(service);
    }

    private static bool TryTake(List<ServiceKey> requests, out ServiceKey service)
    {
        if (requests.Count == 0)
        {
            service = default;
            return false;
        }

        service = requests[0];
        requests.RemoveAt(0);
        return true;
    }
}
