using System.Runtime.CompilerServices;
using System.Threading;
using LiteNetLib;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Multiplayer.Protocol;

/// <summary>
/// Logs an error when received messages do not seem to be released. LiteNetLib makes a new reader only while every other
/// one is in use, so the number of different readers stays at the most that were ever in use at once, unless they leak.
/// </summary>
internal sealed class ReceiveBufferLeakCheck(ILogger logger)
{
    /// <summary>More than should ever be in use at once. An error is logged each time this many more are.</summary>
    public const int SuspectedLeak = 2048;

    // Weak, so a reader that was dropped without being released can still be collected
    private readonly ConditionalWeakTable<NetPacketReader, object> _seen = new();
    private readonly object _mark = new();
    private int _readers;

    /// <summary>Called for every received message. Safe on any thread.</summary>
    public void OnReceived(NetPacketReader reader)
    {
        if (_seen.TryGetValue(reader, out _))
            return;

        _seen.Add(reader, _mark);
        var readers = Interlocked.Increment(ref _readers);
        if (readers % SuspectedLeak == 0)
            logger.LogError("Suspected leak: {Count} received messages were not released. A message handler has to call Release on the reader it is given", readers);
    }
}
