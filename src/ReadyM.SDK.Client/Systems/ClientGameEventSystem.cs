using Friflo.Engine.ECS.Systems;
using ReadyM.Api.Multiplayer.ECS;

namespace ReadyM.SDK.Client.Systems;

internal sealed class ClientGameEventSystem(GameEventQueue events) : BaseSystem
{
    protected internal override void OnUpdateGroup() => events.Drain();
}
