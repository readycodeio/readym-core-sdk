namespace ReadyM.SDK.Events;

internal interface INetworkedEventTable
{
    void Declare<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent;

    void AddHandlers<T>(INetworkedEventHandlers<T> handlers) where T : struct, INetworkedEvent;
}
