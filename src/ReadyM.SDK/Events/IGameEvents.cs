namespace ReadyM.SDK.Events;

/// <summary>Allows raising game events.</summary>
public interface IGameEvents
{
    /// <summary>Raises the event. The origin is this client, or the server.</summary>
    void Raise<T>(T networkEvent) where T : struct, INetworkedEvent;
}
