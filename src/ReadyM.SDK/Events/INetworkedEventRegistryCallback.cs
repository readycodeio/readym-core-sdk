namespace ReadyM.SDK.Events;

internal interface INetworkedEventRegistryCallback
{
    void AcceptEvent<T>(INetworkedEventContract<T> contract, IReadOnlyList<INetworkedEventHandlers<T>> handlers)
        where T : struct, INetworkedEvent;
}
