namespace ReadyM.SDK.Events;

/// <summary>Allows raising game events.</summary>
public interface IGameEvents
{
    /// <summary>
    /// Raises the event as this client or the server. An event declared with <c>Replication.None</c> stays on
    /// this host. Only the server runs Validate and Filter. Both sides run Apply and Observe on acceptance.
    /// </summary>
    void Raise<T>(T networkEvent) where T : struct, IGameEvent;
}
