using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>
/// What the host gives every runtime instance: the one entry into the whole exported surface, and Provide, through which
/// an instance announces the functions its mod exports to other mods (their ids, and the schema chunk describing them);
/// calls to those ids then reach it through its runtime's Call.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmHostApi
{
    public const uint CurrentVersion = 3;

    public uint AbiVersion;
    public uint Size;
    public delegate* unmanaged<RmCall*, int> Invoke;
    public delegate* unmanaged<nint, ulong*, int, byte*, int, RmError*, int> Provide;
}
