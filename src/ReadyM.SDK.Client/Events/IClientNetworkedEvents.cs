using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>Allows raising networked events from a client, which may predict them while it waits for the server.</summary>
public interface IClientNetworkedEvents : INetworkedEvents
{
    /// <summary>Raises the event. The origin is this client.</summary>
    /// <returns>A handle to provide prediction and rollback logic with while the client waits for the answer.</returns>
    new INetworkedEventRaise Raise<T>(T networkEvent) where T : struct, INetworkedEvent;
}
