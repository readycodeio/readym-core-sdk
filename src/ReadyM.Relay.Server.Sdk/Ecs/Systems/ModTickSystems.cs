using Microsoft.Extensions.Logging;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;

namespace ReadyM.Relay.Server.Sdk.Ecs.Systems;

// Ticked on the ECS thread
internal sealed class ModTickSystems(
    IEnumerable<ModSystemBase> systems,
    INetworkTime netTime,
    IChangeTrackingStore changes,
    ILogger<ModTickSystems> logger) : IDisposable
{
    public struct NativeBinding
    {
        public required IntPtr Tick;   // TickSystemsDelegate
    }

    private readonly PinnedDelegateStore _pinnedDelegates = new(logger);

    private readonly ModSystemBase[] _systems = systems.ToArray();

    public NativeBinding CreateNativeBinding() => new()
    {
        Tick = _pinnedDelegates.PinDelegate<TickSystemsDelegate>(Tick),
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

    public void Dispose() => _pinnedDelegates.Dispose();
}
