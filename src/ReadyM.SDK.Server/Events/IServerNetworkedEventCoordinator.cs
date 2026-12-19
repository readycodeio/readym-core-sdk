namespace ReadyM.SDK.Server.Events;

/// <summary>
/// One event's coordinator, named by its event type as NativeInitRegistration names its component, so
/// ServerNetworkedEvents takes every coordinator at once.
/// </summary>
internal interface IServerNetworkedEventCoordinator
{
    Type EventType { get; }
}
