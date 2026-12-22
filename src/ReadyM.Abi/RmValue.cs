using System.Runtime.InteropServices;
using System.Text;

namespace ReadyM.Abi;

/// <summary>
/// One argument or return slot. Integers and bools sit in <see cref="I"/>, doubles in <see cref="F"/>, a string as UTF-8
/// at <see cref="P"/> with <see cref="Len"/> bytes, borrowed for the call. 32 bytes; not a union in the PoC.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmValue
{
    public RmValueKind Kind;
    public uint Len;
    public long I;
    public double F;
    public nint P;

    public static RmValue Bool(bool value) => new() { Kind = RmValueKind.Bool, I = value ? 1 : 0 };
    public static RmValue I32(int value) => new() { Kind = RmValueKind.I32, I = value };
    public static RmValue U32(uint value) => new() { Kind = RmValueKind.U32, I = value };
    public static RmValue I64(long value) => new() { Kind = RmValueKind.I64, I = value };
    public static RmValue F64(double value) => new() { Kind = RmValueKind.F64, F = value };

    /// <summary>A function the sending runtime keeps under this id until the receiver releases it.</summary>
    public static RmValue Ref(long id) => new() { Kind = RmValueKind.Ref, I = id };

    /// <summary>A string slot over UTF-8 bytes the caller keeps alive for the call.</summary>
    public static RmValue Str(byte* utf8, int length) => new() { Kind = RmValueKind.Str, P = (nint)utf8, Len = (uint)length };

    /// <summary>A struct as its bytes. The memory is the sender's, and must outlive the call.</summary>
    public static RmValue Bytes(void* bytes, int length) => new() { Kind = RmValueKind.Bytes, P = (nint)bytes, Len = (uint)length };

    /// <summary>The struct those bytes are, copied out. Bytes of another size are not that struct.</summary>
    public readonly T ReadBytes<T>() where T : unmanaged
        => Len == sizeof(T) ? System.Runtime.CompilerServices.Unsafe.ReadUnaligned<T>((void*)P)
            : throw new ArgumentException($"{typeof(T).Name} is {sizeof(T)} bytes, and {Len} came.");

    public readonly bool ReadBool() => I != 0;
    public readonly int ReadI32() => (int)I;
    public readonly uint ReadU32() => (uint)I;
    public readonly long ReadI64() => I;
    public readonly double ReadF64() => F;
    public readonly long ReadRef() => I;
    public readonly string ReadString() => Len == 0 ? string.Empty : Encoding.UTF8.GetString((byte*)P, (int)Len);
}
