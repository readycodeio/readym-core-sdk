using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Systems;

internal sealed class ServerGameEventSystem(GameEventCoordinator events) : ModSystemBase
{
    protected override void OnUpdate(UpdateTick tick) => events.Drain();
}
