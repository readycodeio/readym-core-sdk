using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;

namespace ReadyM.SDK.Server.Systems;

internal sealed class ServerGameEventSystem(GameEventQueue events) : ModSystemBase
{
    protected override void OnUpdate(UpdateTick tick) => events.Drain();
}
