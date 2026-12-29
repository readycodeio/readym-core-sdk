using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Services;

/// <summary>
/// Starts the [Service]s on the managed mod side, as the one hosted service that does. DI hands it every [Service] in
/// registration order, all built in Bind step 5 with ModSystemUpdates.
/// <para>
/// ServerSdk.Register declares it first among the hosted services, so the services start before ModArchetypeRegistry,
/// the RPC handlers and the networked event coordinators.
/// </para>
/// </summary>
internal sealed class ServiceStarter(IEnumerable<IService> services, ILogger logger) : IHostedService
{
    private readonly IReadOnlyList<IService> _services = [.. services];

    /// <summary>
    /// Starts each service that declared a Start, in the order ServiceOrdering gives the default start order of each,
    /// which is registration order. Start phase.
    /// </summary>
    public void OnScopeStart()
    {
        var started = ServiceOrdering.Sort(
            _services.OfType<IStartedService>().ToList(),
            service => service.GetType(),
            _ => new ServiceOrder(UpdateOrderAttribute.DefaultPriority, null, null));

        foreach (var service in started)
        {
            try
            {
                service.Start();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Service start {Service}.Start, or its first OnEnabled, of mod '{Mod}' threw, the service runs without the rest of it",
                    service.GetType().FullName, service.GetType().Assembly.GetName().Name);
            }
        }

        logger.LogInformation("Started {Count} service(s)", started.Count);
    }

    // The container disposes the services themselves
    public void Dispose()
    {
    }
}
