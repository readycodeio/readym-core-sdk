namespace ReadyM.SDK.Events;

/// <summary>Allows raising game events.</summary>
public interface IGameEvents
{
    /// <summary>
    /// Queues a copy on the ECS thread. An event declared with <c>Replication.None</c> stays on
    /// this host. Only the server runs Validate and Filter. Both sides run Apply and Observe on acceptance.
    /// </summary>
    /// <remarks>
    /// Handlers and sends run during client receive or server message processing. A handler's own raises
    /// join the tail of the same queue, after events already waiting, and run in the same pass.
    /// </remarks>
    void Raise<T>(T networkEvent) where T : struct, IGameEvent;
}
