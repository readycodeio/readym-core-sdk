using System.Runtime.InteropServices;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Native.Container;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

// The managed twin of the AOT side's NetworkedEventRegistry, which needs only each event's code and name
internal sealed class ModNetworkedEventRegistry(IEnumerable<INetworkedEventRegistration> registrations)
    : NetworkedEventRegistryBase(registrations, RpcSide.Server)
{
    public struct NativeBinding
    {
        public required IntPtr RegisterModEvent;   // RegisterModNetworkedEventDelegate
        public required IntPtr Complete;           // CompleteModNetworkedEventRegistrationDelegate
    }

    private sealed class CarryCallback(RegisterModNetworkedEventDelegate registerModEvent) : INetworkedEventRegistryCallback
    {
        public void AcceptEvent<T>(INetworkedEventContract<T> contract, IReadOnlyList<INetworkedEventHandlers<T>> handlers)
            where T : struct, INetworkedEvent
            => registerModEvent(contract.Code, new NativeString256($"{typeof(T).Name} ({typeof(T).Assembly.GetName().Name})", false));
    }

    // After the RPC contract registry is sealed: a contract's code holds its set's offset only from then on
    public void Bind(NativeBinding binding)
    {
        Accept(new CarryCallback(Marshal.GetDelegateForFunctionPointer<RegisterModNetworkedEventDelegate>(binding.RegisterModEvent)));

        Marshal.GetDelegateForFunctionPointer<CompleteModNetworkedEventRegistrationDelegate>(binding.Complete)();
    }
}
