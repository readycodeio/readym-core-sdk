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
    public static void ReturnString(RmCall* call, string? value) => call->Rets[0] = Text(ref t_scratch, ref t_scratchCapacity, value);

    /// <summary>The same for a second result, in a buffer of its own: what a try pattern found.</summary>
    public static void ReturnString(RmCall* call, int index, string? value)
    {
        if (index == 0) ReturnString(call, value);
        else call->Rets[index] = Text(ref t_second, ref t_secondCapacity, value);
    }

    [ThreadStatic] private static byte* t_second;
    [ThreadStatic] private static int t_secondCapacity;
    [ThreadStatic] private static byte* t_bytes;
    [ThreadStatic] private static int t_bytesCapacity;
    [ThreadStatic] private static byte*[]? t_args;
    [ThreadStatic] private static int[]? t_argCapacity;

    /// <summary>A struct result, as its bytes in this thread's scratch: valid until the next struct returned on this thread.</summary>
    public static void ReturnBytes<T>(RmCall* call, int index, in T value) where T : unmanaged
    {
        if (sizeof(T) > t_bytesCapacity)
        {
            t_bytes = (byte*)System.Runtime.InteropServices.NativeMemory.Realloc(t_bytes, (nuint)sizeof(T));
            t_bytesCapacity = sizeof(T);
        }

        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(t_bytes, value);
        call->Rets[index] = RmValue.Bytes(t_bytes, sizeof(T));
    }

    /// <summary>
    /// Text as an argument of a callback, in one of this thread's argument buffers: valid until that slot is used
    /// again, so the receiver reads its arguments before it does anything else, as every proxy does.
    /// </summary>
    public static RmValue StrArg(int slot, string? value)
    {
        t_args ??= new byte*[8];
        t_argCapacity ??= new int[8];
        return Text(ref t_args[slot], ref t_argCapacity[slot], value);
    }

    private static int s_nextSubscription;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Action> s_subscriptions = new();

    /// <summary>Keeps how a subscription to an exported event is ended, and gives the id that ends it.</summary>
    public static int Subscribe(Action end)
    {
        var id = System.Threading.Interlocked.Increment(ref s_nextSubscription);
        s_subscriptions[id] = end;
        return id;
    }

    /// <summary>Ends that subscription. One already ended, or never begun, is nothing to end.</summary>
    public static void Unsubscribe(int id)
    {
        if (s_subscriptions.TryRemove(id, out var end))
            end();
    }

    private static RmValue Text(ref byte* t_scratch, ref int t_scratchCapacity, string? value)
    {
        value ??= string.Empty;
        var needed = Math.Max(1, Encoding.UTF8.GetMaxByteCount(value.Length));
        if (needed > t_scratchCapacity)
        {
            t_scratch = (byte*)System.Runtime.InteropServices.NativeMemory.Realloc(t_scratch, (nuint)needed);
            t_scratchCapacity = needed;
        }

        var length = Encoding.UTF8.GetBytes(value, new Span<byte>(t_scratch, t_scratchCapacity));
        return RmValue.Str(t_scratch, length);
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
