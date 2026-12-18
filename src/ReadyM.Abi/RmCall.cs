using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>
/// One call through the host's invoke: the function id, the calling runtime instance, and argument and return slots the
/// caller owns for the duration of the call.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmCall
{
    public ulong Fn;
    public nint Caller;
    public int Argc;
    public int Retc;
    public RmValue* Args;
    public RmValue* Rets;
    public RmError* Error;
}
