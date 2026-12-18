using System.Runtime.InteropServices;
using System.Text;

namespace ReadyM.Abi;

/// <summary>A status code and a NUL-terminated UTF-8 message, written by whoever failed.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmError
{
    public const int MessageCapacity = 256;

    public int Code;
    public fixed byte Message[MessageCapacity];

    /// <summary>Sets the code and the message, cut to fit with its terminator; never throws.</summary>
    public void Set(int code, string message)
    {
        Code = code;
        fixed (byte* buffer = Message)
        {
            var span = new Span<byte>(buffer, MessageCapacity);
            span.Clear();
            var max = MessageCapacity - 1;
            var written = Encoding.UTF8.GetByteCount(message) <= max
                ? Encoding.UTF8.GetBytes(message, span[..max])
                : Utf8Prefix(message, span[..max]);
            span[written] = 0;
        }
    }

    public readonly string GetMessage()
    {
        fixed (byte* buffer = Message)
        {
            var span = new ReadOnlySpan<byte>(buffer, MessageCapacity);
            var end = span.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end < 0 ? span : span[..end]);
        }
    }

    // As many whole characters as fit, so a cut never splits a multi-byte sequence
    private static int Utf8Prefix(string message, Span<byte> into)
    {
        var encoder = Encoding.UTF8.GetEncoder();
        encoder.Convert(message, into, flush: true, out _, out var bytesUsed, out _);
        return bytesUsed;
    }
}
