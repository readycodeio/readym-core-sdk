using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>What the host gives every runtime instance: the one entry into the whole exported surface.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmHostApi
{
    public const uint CurrentVersion = 1;

    public uint AbiVersion;
    public uint Size;
    public delegate* unmanaged<RmCall*, int> Invoke;
}
