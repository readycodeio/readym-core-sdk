using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;

namespace ReadyM.SDK.Services;

/// <summary>
/// Starts the [Service]s on the managed mod side, as the one hosted service that does, and stops them. DI hands it every
/// [Service] in registration order, all built in Bind step 5 with ModSystemUpdates.
/// <para>
/// ServerSdk.Register declares it first among the hosted services, so the services start before ModArchetypeRegistry,
/// the RPC handlers and the networked event coordinators.
/// </para>
/// </summary>
internal sealed class ServiceStarter(IEnumerable<IService> services, ILogger logger, ServiceSchedule? schedule = null) : IHostedService
{
    // In registration order, which is the start order; Stop walks it backwards
    private readonly IReadOnlyList<IService> _services = [.. services];

    /// <summary>Starts each service that declared a Start, in registration order. Start phase.</summary>
    public void OnScopeStart()
    {
        var count = 0;

        foreach (var service in _services)
        {
            if (service is not IStartedService started)
                continue;

            count++;

            try
            {
                started.Start();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Service start {Service}.Start, or its first OnEnabled, of mod '{Mod}' threw, the service runs without the rest of it",
                    service.GetType().FullName, service.GetType().Assembly.GetName().Name);
            }
        }

        logger.LogInformation("Started {Count} service(s)", count + (schedule?.StartScripts() ?? 0));
    }

    /// <summary>
    /// Stops each service that declared a Stop, with a Start or without, in reverse start order. Whoever ends the mods calls
    /// it once, before disposing the container, so every service and everything it uses is still there.
    /// </summary>
    public void Stop()
    {
        schedule?.StopScripts();

        for (var i = _services.Count - 1; i >= 0; i--)
        {
            if (_services[i] is not IStoppedService service)
                continue;

            try
            {
                service.Stop();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Service stop {Service}.Stop of mod '{Mod}' threw, the rest of it is skipped and the other services are stopped",
                    service.GetType().FullName, service.GetType().Assembly.GetName().Name);
            }
        }
    }

    // Stop has run by now, called by whoever disposes the container
    public void Dispose()
    {
    }
}
