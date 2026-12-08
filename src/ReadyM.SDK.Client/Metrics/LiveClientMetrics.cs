using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.SDK.Client.Relay;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// The metrics of the running client: <see cref="ClientMetrics"/> fed by the client's own update loop and its
/// connection to the server. This is what the container hands out as <see cref="IClientMetrics"/>.
/// </summary>
/// <remarks>Collecting starts when this is first resolved, the container being lazy.</remarks>
internal sealed class LiveClientMetrics : IClientMetrics
{
    private readonly ClientMetrics _metrics;

    public LiveClientMetrics(Store world, ClientEcsUpdateLoop loop, IRelayClient relay)
    {
        _metrics = new ClientMetrics(world.SystemRoot, () => world.EntityCount, () => relay.PacketLossPercent);
        loop.Updated += _metrics.RecordFrame;
        relay.OnPingUpdated += _metrics.RecordPing;
    }

    public ClientMetricsSample[] History() => _metrics.History();

    public IDisposable Subscribe(Action<ClientMetricsSample> onSample) => _metrics.Subscribe(onSample);
}
