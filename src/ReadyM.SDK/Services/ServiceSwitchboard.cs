using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Services;

/// <summary>
/// The IServices a mod resolves on the managed mod side, and the one class holding Switch. Every dependency is a
/// constructor parameter: the services DI built under IService, and the logger. It resolves nothing.
/// </summary>
internal sealed class ServiceSwitchboard : IServices
{
    private readonly Dictionary<Type, IService> _byType;
    private readonly ILogger _logger;

    public ServiceSwitchboard(IEnumerable<IService> services, ILogger logger)
    {
        _byType = services.ToDictionary(service => service.GetType());
        _logger = logger;
    }

    public void Enable<TService>() where TService : class, IService => Switch<TService>(true);

    public void Disable<TService>() where TService : class, IService => Switch<TService>(false);

    public bool IsEnabled<TService>() where TService : class, IService => Get<TService>().Switch.On;

    private IService Get<TService>() where TService : class, IService
        => _byType.TryGetValue(typeof(TService), out var service)
            ? service
            : throw new InvalidOperationException($"{typeof(TService).Name} is not a [Service] of these mods.");

    private void Switch<TService>(bool enabled) where TService : class, IService
    {
        var service = Get<TService>();

        if (service.Switch.On == enabled)
        {
            // Saying it twice is one mod disagreeing with another, or with itself: worth seeing, not worth bringing
            // the game down over
            _logger.LogWarning("{Service} is already {State}, so nothing was done.",
                typeof(TService).Name, enabled ? "enabled" : "disabled");
            return;
        }

        service.Switch.Set(enabled);
        service.Switched(enabled);
    }
}
