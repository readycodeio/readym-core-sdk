using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Services;

/// <summary>CLR services have distinct types. Script services are identified by their mod and declared name.</summary>
internal readonly record struct ServiceKey(Type? Clr, string Mod, string Name)
{
    /// <summary>The name a log entry about the service gives.</summary>
    internal string FullName => Clr?.FullName ?? Name;

    internal static ServiceKey Of(Type type) => new(type, type.Assembly.GetName().Name ?? "(unnamed assembly)", type.Name);
    internal static ServiceKey Of(IService service) => service is IScriptService script ? script.Key : Of(service.GetType());
}

internal interface IScriptService : IUpdatingService, IStartedService, IStoppedService
{
    ServiceKey Key { get; }
    (int Priority, ServiceKey[] Before, ServiceKey[] After) Order { get; }
}

/// <summary>One per client or server container. Changes made during a tick never change the list being enumerated.</summary>
internal sealed class ServiceSchedule(ServiceSwitchboard switches, ILogger logger)
{
    private readonly Dictionary<ServiceKey, IService> _services = [];
    private readonly Dictionary<ServiceKey, (int Priority, ServiceKey[] Before, ServiceKey[] After)> _orders = [];
    private readonly List<IScriptService> _pending = [];
    private IReadOnlyList<IUpdatingService>? _ordered;
    private bool _started;

    public void Bind(IEnumerable<IService> services, IEnumerable<ServiceDeclaration> declarations)
    {
        foreach (var declaration in declarations)
        {
            var order = declaration.Order;
            _orders.Add(ServiceKey.Of(declaration.Service),
                (order.Priority, order.Before.Select(ServiceKey.Of).ToArray(), order.After.Select(ServiceKey.Of).ToArray()));
        }
        foreach (var service in services)
        {
            var key = ServiceKey.Of(service);
            if (service is IUpdatingService && !_orders.ContainsKey(key))
                throw new InvalidOperationException($"{key.Clr!.FullName} updates but declares no update order. Register it through ServiceRegistrationHelper.RegisterUpdating.");
            _services.Add(key, service);
        }
    }

    public void Add(IScriptService service)
    {
        _services.Add(service.Key, service);
        _orders.Add(service.Key, service.Order);
        try
        {
            if (_started || _ordered is not null)
                _ordered = Sort();
            _pending.Add(service);
        }
        catch
        {
            _orders.Remove(service.Key);
            _services.Remove(service.Key);
            throw;
        }
    }

    public void Remove(IScriptService service)
    {
        if (!ReferenceEquals(Find(service.Key), service))
            return;
        _services.Remove(service.Key);
        _pending.Remove(service);
        _orders.Remove(service.Key);
        switches.Forget(service.Key);
        _ordered = null;

        try
        {
            service.Stop();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Service stop {Service}.Stop of mod '{Mod}' threw, the rest of it is skipped and the other services are stopped",
                service.Key.FullName, service.Key.Mod);
        }
    }

    public IService? Find(ServiceKey key) => _services.TryGetValue(key, out var service) ? service : null;

    public void SealStartup() => _ordered ??= Sort();

    // Check a client's constraints while Init can still roll back the offending script.
    // Other mods may still supply a missing target. Only warn when the full schedule is sealed.
    internal void ValidateOrder() => Sort(warnUnknown: false);

    private List<IUpdatingService> Sort(bool warnUnknown = true) => ServiceOrdering.Sort(
        _services.Values.OfType<IUpdatingService>().ToList(), ServiceKey.Of,
        service => _orders[ServiceKey.Of(service)], key => key.Name,
        warnUnknown ? (named, by) => logger.LogWarning("{Service} orders its update against {Named}, which updates nothing here, so the constraint is ignored. The mod declaring it is probably not installed.", by.Name, named.Name) : null);

    public int StartScripts()
    {
        _started = true;
        var batch = _pending.ToArray();
        _pending.Clear();
        foreach (var service in batch)
        {
            try
            {
                service.Start();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Service start {Service}.Start, or its first OnEnabled, of mod '{Mod}' threw, the service runs without the rest of it",
                    service.Key.FullName, service.Key.Mod);
            }
        }
        return batch.Length;
    }

    public IReadOnlyList<IUpdatingService> BeginTick()
    {
        var current = _ordered ??= Sort();
        if (_started && _pending.Count != 0)
            StartScripts();
        return current;
    }

    /// <summary>Part of ServiceStarter's Stop: the scripts started last, so they stop first, in reverse order.</summary>
    public void StopScripts()
    {
        foreach (var service in _services.Values.OfType<IScriptService>().Reverse().ToArray())
            Remove(service);
    }
}
