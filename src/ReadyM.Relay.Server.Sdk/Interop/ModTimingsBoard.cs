using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer.Metrics;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <summary>
/// Where the mods' runtime leaves what its services cost, for the server to pick up. A released server and its
/// mods are two .NET runtimes in one process, so the server cannot read the mods' timings where they are added
/// up: once a second the thread that updates the services posts the last window here as JSON, and the server
/// copies it out through <see cref="ReadModTimingsDelegate"/> whenever it samples. The same binding hands over this
/// runtime's <see cref="RuntimeCounters"/>, which the server's sampler reads beside the timings.
/// </summary>
/// <remarks>
/// POSTED BY ONE THREAD, READ BY ANY. The two share one reference to an array nobody changes, and one timestamp.
/// <para>
/// READING IS ALSO ASKING. Services are only timed while somebody read within <see cref="Lease"/>, so a server
/// nobody is watching pays nothing for it, and nothing has to be switched off when the watcher goes.
/// </para>
/// </remarks>
internal sealed class ModTimingsBoard(ILogger<ModTimingsBoard> logger) : IDisposable
{
    public struct NativeBinding
    {
        public required IntPtr ReadModTimings;        // ReadModTimingsDelegate
        public required IntPtr ReadRuntimeCounters;   // ReadRuntimeCountersDelegate
    }

    /// <summary>Three samples of the server's: one late read does not stop the timing, a watcher gone does.</summary>
    public static readonly long Lease = 3 * Stopwatch.Frequency;

    private readonly PinnedDelegateStore _pinnedDelegates = new(logger);

    private byte[] _posted = [];
    private long _lastRead;
    private int _everRead;

    /// <summary>Whether somebody read recently enough for the services to be timed. In <see cref="Stopwatch"/> ticks.</summary>
    public bool IsWatched(long now)
        => Volatile.Read(ref _everRead) != 0 && now - Volatile.Read(ref _lastRead) < Lease;

    /// <summary>UPDATE THREAD. The window that just closed.</summary>
    public void Post(ModSample[] mods)
        => Volatile.Write(ref _posted, JsonSerializer.SerializeToUtf8Bytes(mods, ModTimingsJson.Default.ModSampleArray));

    /// <summary>UPDATE THREAD. Nobody watches, so what was posted describes a second long gone.</summary>
    public void Clear()
    {
        if (Volatile.Read(ref _posted).Length > 0)
            Volatile.Write(ref _posted, []);
    }

    /// <summary>
    /// ANY THREAD. Copies the last window posted into <paramref name="buffer"/> and says how many bytes that was:
    /// none when nothing is posted, and the size it needs, negated, when the buffer is too small for it.
    /// </summary>
    public int Read(Span<byte> buffer, long now)
    {
        Volatile.Write(ref _lastRead, now);
        Volatile.Write(ref _everRead, 1);

        var posted = Volatile.Read(ref _posted);
        if (posted.Length > buffer.Length)
            return -posted.Length;

        posted.CopyTo(buffer);
        return posted.Length;
    }

    public unsafe NativeBinding CreateNativeBinding() => new()
    {
        ReadModTimings = _pinnedDelegates.PinDelegate<ReadModTimingsDelegate>(ReadModTimings),
        ReadRuntimeCounters = _pinnedDelegates.PinDelegate<ReadRuntimeCountersDelegate>(ReadRuntimeCounters),
    };

    public void Dispose() => _pinnedDelegates.Dispose();

    // Called by the server's metrics sampler, from its own thread
    private unsafe int ReadModTimings(byte* buffer, int capacity)
        => Read(new Span<byte>(buffer, capacity), Stopwatch.GetTimestamp());

    private static unsafe void ReadRuntimeCounters(RuntimeCounters* counters) => *counters = RuntimeCounters.Read();

    /// <summary>What <see cref="Read"/> copied out, as it was posted.</summary>
    public static ModSample[] Parse(ReadOnlySpan<byte> posted)
        => posted.IsEmpty ? [] : JsonSerializer.Deserialize(posted, ModTimingsJson.Default.ModSampleArray) ?? [];
}

/// <summary>Copies the mods' last timing window into the buffer, as <see cref="ModTimingsBoard.Read"/> does.</summary>
public unsafe delegate int ReadModTimingsDelegate(byte* buffer, int capacity);

[JsonSerializable(typeof(ModSample[]))]
internal sealed partial class ModTimingsJson : JsonSerializerContext;
