using System.Runtime.InteropServices;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;

namespace ReadyM.Relay.Server.Sdk.ConflictResolution;

internal class NetworkTime : INetworkTime
{
    public struct NativeBinding
    {
        public required IntPtr GetCurrentTime;   // GetCurrentTimeDelegate
    }

    private GetCurrentTimeDelegate? _getCurrentTime;

    public void Bind(NativeBinding binding)
        => _getCurrentTime = Marshal.GetDelegateForFunctionPointer<GetCurrentTimeDelegate>(binding.GetCurrentTime);

    public uint GetCurrentTime()
        => (_getCurrentTime ?? throw new InvalidOperationException("NetworkTime is bound in BindNetworkTime, and was called before it."))();
}
