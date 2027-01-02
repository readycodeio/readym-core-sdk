using Friflo.Engine.ECS.Systems;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Systems;

internal sealed class ClientGameEventSystem(GameEventCoordinator events) : BaseSystem
{
    protected internal override void OnUpdateGroup() => events.Drain();
}
