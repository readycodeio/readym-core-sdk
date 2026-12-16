using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Metrics;
using ReadyM.SDK.Client.Relay;
using ReadyM.SDK.Client.Systems;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// The metrics of the running client: <see cref="ClientMetrics"/> fed by the client's own update loop and its
/// connection to the server. This is what the container hands out as <see cref="IClientMetrics"/>.
/// </summary>
/// <remarks>Collecting starts when this is first resolved, the container being lazy.</remarks>
internal sealed class LiveClientMetrics : IClientMetrics
{
    private readonly ClientMetrics _metrics;

    public LiveClientMetrics(ArchetypeRegistry archetypes, EntityStore world, ClientEcsUpdateLoop loop, IRelayClient relay)
    {
        // The system that runs the mods' services is left out of the systems: its services are named one by one instead
        ModSystemUpdates? serviceHost = null;
        var systems = new EcsSystemCosts(archetypes.SystemRoot, system =>
        {
            if (system is not ModSystemUpdates host)
                return false;

            serviceHost = host;
            return true;
        });

        _metrics = new ClientMetrics(new SystemTimings(systems, ClientMetrics.NamedSystems), () => serviceHost?.Timings,
            () => world.Count, () => relay.PacketLossPercent);
        loop.Updated += _metrics.RecordFrame;
        relay.OnPingUpdated += _metrics.RecordPing;
    }

    public ClientMetricsSample[] History() => _metrics.History();

    public IDisposable Subscribe(Action<ClientMetricsSample> onSample) => _metrics.Subscribe(onSample);
}
