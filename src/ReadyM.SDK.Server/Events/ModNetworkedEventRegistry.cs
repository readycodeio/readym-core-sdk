using System.Runtime.InteropServices;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Native.Container;
using ReadyM.SDK.Events;
using ReadyM.SDK.Events.Registry;

namespace ReadyM.SDK.Server.Events;

// The managed mod side's twin of NetworkedEventRegistry. Bind carries each event's code and name to the AOT side's
// ModNetworkedEventRegistration
internal sealed class ModNetworkedEventRegistry(IEnumerable<INetworkedEventRegistration> registrations)
    : NetworkedEventRegistryBase(registrations), INetworkedEventRegistry
{
    public struct NativeBinding
    {
        public required IntPtr RegisterModEvent;   // RegisterModNetworkedEventDelegate
        public required IntPtr Complete;           // CompleteModNetworkedEventRegistrationDelegate
    }

    private sealed class CarryCallback(RegisterModNetworkedEventDelegate registerModEvent) : INetworkedEventRegistryCallback
    {
        public void AcceptEvent<T>(INetworkedEventRegistry registry, INetworkedEventContract<T> contract)
            where T : struct, INetworkedEvent
            => registerModEvent(contract.Code, new NativeString256($"{typeof(T).Name} ({typeof(T).Assembly.GetName().Name})", false));

        public void AcceptModEvent(INetworkedEventRegistry registry, RelayMessageCode code, string name)
            => throw new NotSupportedException($"The managed mod side registers events by their type, so {name} cannot arrive as a mod event here.");
    }

    public INetworkedEventRegistry RegisterEvent<T>(INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent
        => RegisterEventImpl(contract);

    public INetworkedEventRegistry RegisterModEvent(RelayMessageCode code, string name)
        => throw new NotSupportedException($"Mod events without a type only exist on the AOT side; {name} is registered by its type here.");

    // A contract's code is known only once RpcContractRegistry is sealed
    public void Bind(NativeBinding binding)
    {
        Accept(new CarryCallback(Marshal.GetDelegateForFunctionPointer<RegisterModNetworkedEventDelegate>(binding.RegisterModEvent)));

        Marshal.GetDelegateForFunctionPointer<CompleteModNetworkedEventRegistrationDelegate>(binding.Complete)();
    }
}
