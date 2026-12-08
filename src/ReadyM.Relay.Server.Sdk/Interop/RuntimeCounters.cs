using ReadyM.Api.Multiplayer.Metrics;
using System.Runtime.InteropServices;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <exclude/>
[StructLayout(LayoutKind.Sequential)]
public struct RuntimeCounters
{
    private const string RelayRuntimeKey = "ReadyM.RelayRuntime";

    public long AllocatedBytes;

    /// <summary>The time the garbage collector has held the runtime's threads, in <see cref="TimeSpan"/> ticks.</summary>
    public long GcPauseTicks;

    public long HeapBytes;
    public int Gen0Collections;
    public int Gen1Collections;
    public int Gen2Collections;

    /// <summary>1 when this is the relay's own runtime: mods loaded into it have no counters of their own.</summary>
    public byte IsRelayRuntime;

    /// <summary>Marks the calling runtime as the relay's.</summary>
    /// <summary>The same counters in the shape the windows are worked out from, on the client as on the server.</summary>
    internal readonly RuntimeReading ToReading()
        => new(HeapBytes, AllocatedBytes, GcPauseTicks, Gen0Collections, Gen1Collections, Gen2Collections);

    public static void MarkRelayRuntime() => AppContext.SetData(RelayRuntimeKey, true);

    /// <summary>Reads the calling runtime. Only counters the runtime keeps anyway: no collection is forced.</summary>
    public static RuntimeCounters Read() => new()
    {
        AllocatedBytes = GC.GetTotalAllocatedBytes(precise: false),
        GcPauseTicks = GC.GetTotalPauseDuration().Ticks,
        HeapBytes = GC.GetTotalMemory(forceFullCollection: false),
        Gen0Collections = GC.CollectionCount(0),
        Gen1Collections = GC.CollectionCount(1),
        Gen2Collections = GC.CollectionCount(2),
        IsRelayRuntime = AppContext.GetData(RelayRuntimeKey) is true ? (byte)1 : (byte)0,
    };
}

/// <exclude/>
public unsafe delegate void ReadRuntimeCountersDelegate(RuntimeCounters* counters);
