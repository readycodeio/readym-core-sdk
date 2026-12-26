using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.SDK.Events.Registry;

internal sealed class NetworkedEventRegistry(IEnumerable<INetworkedEventRegistration> registrations, ILogger logger)
    : NetworkedEventRegistryBase(registrations), INetworkedEventRegistry
{
    // An initializer, so it is set before the base constructor runs the registrations
    private readonly ILogger _logger = logger;

    public INetworkedEventRegistry RegisterEvent<T>(INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent
    {
        var registry = RegisterEventImpl(contract);

        // Without its code, which a contract may not know yet
        _logger.LogDebug("Registered networked event {EventFullName}", typeof(T).FullName);
        return registry;
    }

    public INetworkedEventRegistry RegisterModEvent(RelayMessageCode code, string name)
    {
        var registry = RegisterModEventImpl(code, name);

        _logger.LogInformation("Registered networked event {Code}: {EventName}", code, name);
        return registry;
    }
}
