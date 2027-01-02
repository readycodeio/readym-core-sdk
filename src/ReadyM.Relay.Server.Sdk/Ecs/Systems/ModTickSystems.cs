using Microsoft.Extensions.Logging;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.Interop;

namespace ReadyM.Relay.Server.Sdk.Ecs.Systems;

// Ticked on the ECS thread
internal sealed class ModTickSystems(
    IEnumerable<ModSystemBase> systems,
    INetworkTime netTime,
    IChangeTrackingStore changes,
    GameEventQueue events,
    ILogger<ModTickSystems> logger) : IDisposable
{
    public struct NativeBinding
    {
        public required IntPtr Tick;   // TickSystemsDelegate
        public required IntPtr DrainGameEvents;   // DrainGameEventsDelegate
    }

    private readonly PinnedDelegateStore _pinnedDelegates = new(logger);

    private readonly ModSystemBase[] _systems = systems.ToArray();

    public NativeBinding CreateNativeBinding() => new()
    {
        Tick = _pinnedDelegates.PinDelegate<TickSystemsDelegate>(Tick),
        DrainGameEvents = _pinnedDelegates.PinDelegate<DrainGameEventsDelegate>(DrainGameEvents),
    };

    public void Tick(float deltaTime, float time)
    {
        foreach (var system in _systems)
        {
            // Mod writes are authoritative: auto-marked, so owned-component overrides reach the owner
            using var _ = ComponentWriteContext.EnterServerAuthoring(netTime.GetCurrentTime(), changes);
            system.Update(deltaTime, time);
        }
    }

    private void DrainGameEvents()
    {
        if (!events.HasWork)
            return;

        try
        {
            // Both the mod tick and each RPC have left their authoring scopes by this point.
            using var _ = ComponentWriteContext.EnterServerAuthoring(netTime.GetCurrentTime(), changes);
            events.Drain();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not drain the server's game events");
        }
    }

    public void Dispose() => _pinnedDelegates.Dispose();
}
