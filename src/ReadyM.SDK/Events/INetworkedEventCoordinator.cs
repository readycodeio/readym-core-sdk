namespace ReadyM.SDK.Events;

// Dispose removes the message handler Subscribe added
internal interface INetworkedEventCoordinator : IDisposable
{
    void Subscribe();
}
