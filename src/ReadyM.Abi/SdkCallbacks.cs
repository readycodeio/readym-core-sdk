using System.Collections.Concurrent;

namespace ReadyM.Abi;

/// <summary>One of a C# mod's functions as the host calls it back: the arguments as the host sent them.</summary>
public unsafe delegate void RmCallbackAdapter(RmValue* args, int argc);

/// <summary>
/// The C# side's functions handed to the host as Refs, by id: registered by a generated proxy, called by the C# runtime's
/// Call, released by its Release, and dropped together when their mod is destroyed.
/// </summary>
public static unsafe class SdkCallbacks
{
    private static readonly ConcurrentDictionary<long, (nint Caller, RmCallbackAdapter Adapter)> Registered = new();
    private static long s_next;

    public static int Count => Registered.Count;

    public static long Register(nint caller, RmCallbackAdapter adapter)
    {
        var id = Interlocked.Increment(ref s_next);
        Registered[id] = (caller, adapter);
        return id;
    }

    /// <summary>False when the id is unknown: released, dropped, or never registered.</summary>
    public static bool TryInvoke(long id, RmValue* args, int argc)
    {
        if (!Registered.TryGetValue(id, out var entry))
            return false;
        entry.Adapter(args, argc);
        return true;
    }

    public static void Release(long id) => Registered.TryRemove(id, out _);

    public static void DropCaller(nint caller)
    {
        foreach (var (id, entry) in Registered)
        {
            if (entry.Caller == caller)
                Registered.TryRemove(id, out _);
        }
    }
}
