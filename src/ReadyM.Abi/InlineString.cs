using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ReadyM.Abi;

/// <summary>
/// Text lying inline in a component or a struct, in 256 bytes: its length in bytes, whether it is UTF-16, then the
/// bytes. The schema's <c>str256</c>. The same bytes in every language, so a struct holding one is copied and passed
/// as it is; to C# it is text.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = Size)]
public unsafe struct InlineString256 : IEquatable<InlineString256>
{
    public const int Size = 256;
    private fixed byte _bytes[Size];

    public override string ToString() => InlineStrings.Read(ref _bytes[0]);

    public static implicit operator string(InlineString256 value) => value.ToString();

    public static implicit operator InlineString256(string? value)
    {
        InlineString256 made = default;
        InlineStrings.Write(ref made._bytes[0], Size, value);
        return made;
    }

    public bool Equals(InlineString256 other) => ToString() == other.ToString();

    public override bool Equals(object? obj) => obj is InlineString256 other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode();
}

/// <summary>The same in 64 bytes: the schema's <c>str64</c>.</summary>
[StructLayout(LayoutKind.Sequential, Size = Size)]
public unsafe struct InlineString64 : IEquatable<InlineString64>
{
    public const int Size = 64;
    private fixed byte _bytes[Size];

    public override string ToString() => InlineStrings.Read(ref _bytes[0]);

    public static implicit operator string(InlineString64 value) => value.ToString();

    public static implicit operator InlineString64(string? value)
    {
        InlineString64 made = default;
        InlineStrings.Write(ref made._bytes[0], Size, value);
        return made;
    }

    public bool Equals(InlineString64 other) => ToString() == other.ToString();

    public override bool Equals(object? obj) => obj is InlineString64 other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode();
}

/// <summary>The one reading and writing of an inline string's bytes.</summary>
public static unsafe class InlineStrings
{
    public static string Read(ref byte first)
    {
        int length = first;
        if (length == 0)
            return "";

        var bytes = new ReadOnlySpan<byte>(Unsafe.AsPointer(ref Unsafe.Add(ref first, 2)), length);
        return Unsafe.Add(ref first, 1) != 0 ? new string(MemoryMarshal.Cast<byte, char>(bytes)) : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Written as UTF-8. Text that does not fit in the size less its two leading bytes is refused, never cut.</summary>
    public static void Write(ref byte first, int size, string? text)
    {
        var into = new Span<byte>(Unsafe.AsPointer(ref first), size);
        into.Clear();
        if (string.IsNullOrEmpty(text))
            return;

        var length = Encoding.UTF8.GetByteCount(text);
        if (length > size - 2)
            throw new ArgumentException($"The text takes {length} bytes, and this string holds {size - 2}.");

        Encoding.UTF8.GetBytes(text, into[2..]);
        first = (byte)length;
    }
}
