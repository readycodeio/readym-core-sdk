using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>
/// What every language runtime gives the host. Create returns 0 on failure, with the error set; NoEntry means the mod
/// has nothing for this runtime to run, which is not a failure.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmRuntimeApi
{
    public uint AbiVersion;
    public uint Size;
    public delegate* unmanaged<RmHostApi*, RmModInfo*, RmError*, nint> Create;
    public delegate* unmanaged<nint, RmPhase, RmError*, int> Phase;
    public delegate* unmanaged<nint, void> Destroy;
}
