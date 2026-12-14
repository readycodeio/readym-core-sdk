using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;

namespace ReadyM.SDK.Services;

/// <summary>The client's IServices. It reaches a service the same way anything else does.</summary>
// FixMe(2026-10-19-twins-scan-sdk-mods): this resolves each service from the container it holds and switches it at once.
// Row 8 moves the client onto the ServiceSwitchboard record and the switch phase; this class and ServiceRegistry's
// registration of it go.
internal sealed class ServiceSwitchboardFixMe(IDependencyContainer container) : IServices
{
    public void Enable<TService>() where TService : class, IService => Switch<TService>(true);

    public void Disable<TService>() where TService : class, IService => Switch<TService>(false);

    public bool IsEnabled<TService>() where TService : class, IService
        => container.Resolve<TService>().Switch.On;

    private void Switch<TService>(bool enabled) where TService : class, IService
    {
        var service = container.Resolve<TService>();

        if (service.Switch.On == enabled)
        {
            // Saying it twice is one mod disagreeing with another, or with itself. Worth seeing,
            // not worth bringing the game down over.
            container.Resolve<ILogger>().LogWarning(
                "{Service} is already {State}, so nothing was done.",
                typeof(TService).Name,
                enabled ? "enabled" : "disabled");

            return;
        }

        service.Switch.Set(enabled);
        service.Switched(enabled);
    }
}
