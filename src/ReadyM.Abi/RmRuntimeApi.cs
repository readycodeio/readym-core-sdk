using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>
/// What every language runtime gives the host. Create returns 0 on failure, with the error set; NoEntry means the mod
/// has nothing for this runtime to run, which is not a failure. Call runs a function the instance handed out as a Ref
/// (Fn 0) or one of its exports (Fn set); Release says the host no longer holds a Ref.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmRuntimeApi
{
    public uint AbiVersion;
    public uint Size;
    public delegate* unmanaged<RmHostApi*, RmModInfo*, RmError*, nint> Create;
    public delegate* unmanaged<nint, RmPhase, RmError*, int> Phase;
    public delegate* unmanaged<nint, void> Destroy;
    public delegate* unmanaged<nint, long, RmCall*, int> Call;
    public delegate* unmanaged<nint, long, void> Release;
}
