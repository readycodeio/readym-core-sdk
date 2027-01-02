using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>Allows raising game events from a client, which may predict them while it waits for the server.</summary>
public interface IClientGameEvents : IGameEvents
{
    /// <summary>Queues the event from this client for dispatch after client receive. Prediction is available immediately.</summary>
    /// <returns>
    /// A handle for prediction and rollback while waiting for the server. A local event has no reply or timeout.
    /// Calling <c>Predicting</c> or <c>Rollback</c> on its handle throws <see cref="InvalidOperationException"/>.
    /// </returns>
    new INetworkedEventRaise Raise<T>(T gameEvent) where T : struct, IGameEvent;
}
