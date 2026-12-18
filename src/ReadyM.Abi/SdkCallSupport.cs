using System.Buffers;
using System.Text;

namespace ReadyM.Abi;

/// <summary>What the generated proxies and dispatch share: UTF-8 buffers, raising a host error, writing one.</summary>
public static unsafe class SdkCallSupport
{
    /// <summary>The string as UTF-8 in a pooled buffer; give it back with <see cref="ReturnUtf8"/>.</summary>
    public static byte[] RentUtf8(string value, out int length)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, Encoding.UTF8.GetMaxByteCount(value.Length)));
        length = Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
        return buffer;
    }

    public static void ReturnUtf8(byte[] buffer) => ArrayPool<byte>.Shared.Return(buffer);

    /// <summary>Calls the host; a status other than Ok becomes an <see cref="SdkException"/> carrying the host's message.</summary>
    public static void Invoke(RmHostApi* host, RmCall* call)
    {
        RmError error = default;
        call->Error = &error;
        var status = host->Invoke(call);
        call->Error = null;
        if (status == RmStatus.Ok)
            return;

        var message = error.GetMessage();
        throw new SdkException(status, message.Length > 0 ? message : $"The host refused function {call->Fn:x16} with status {status}");
    }

    // One per thread, grown as needed and kept for the thread's life: a returned string lives here until the next call
    [ThreadStatic] private static byte* t_scratch;
    [ThreadStatic] private static int t_scratchCapacity;

    /// <summary>
    /// A string return, as UTF-8 in this thread's scratch buffer: valid until the next call returning a string on this
    /// thread, so the caller copies it at once, as every proxy and runtime does.
    /// </summary>
    public static void ReturnString(RmCall* call, string? value)
    {
        value ??= string.Empty;
        var needed = Math.Max(1, Encoding.UTF8.GetMaxByteCount(value.Length));
        if (needed > t_scratchCapacity)
        {
            t_scratch = (byte*)System.Runtime.InteropServices.NativeMemory.Realloc(t_scratch, (nuint)needed);
            t_scratchCapacity = needed;
        }

        var length = Encoding.UTF8.GetBytes(value, new Span<byte>(t_scratch, t_scratchCapacity));
        call->Rets[0] = RmValue.Str(t_scratch, length);
    }

    public static int BadArgument(RmCall* call, string message) => Fail(call, RmStatus.BadArgument, message);

    /// <summary>An exception from the host's implementation, as the error the caller reads; nothing unwinds past here.</summary>
    public static int Fail(RmCall* call, Exception exception) => Fail(call, RmStatus.Error, $"{exception.GetType().Name}: {exception.Message}");

    public static int Fail(RmCall* call, int code, string message)
    {
        if (call->Error != null)
            call->Error->Set(code, message);
        return code;
    }
}
