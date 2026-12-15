using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Interop;

// Thread affinity: its owner's thread.
internal class PinnedDelegateStore(ILogger logger) : IDisposable
{
    // --- [OWNED] its owner's thread ----------------------------------------------------------------------------------
    // NO LOCK: only its owner touches these, on its owner's thread.

    // By instance: two delegates to the same method are equal, yet each has its own function pointer to keep alive.
    private readonly Dictionary<Delegate, GCHandle> _pinnedDelegates = new(ByInstance.Comparer);

    // Set by Dispose, after which pinning and unpinning throw
    private bool _disposed;

    // Reports a missed Dispose from the finalizer
    private readonly ILogger _logger = logger;

    // --- END [OWNED] -------------------------------------------------------------------------------------------------

    public IntPtr PinDelegate<TDelegate>(TDelegate del)
        where TDelegate : Delegate
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(PinnedDelegateStore));

        if (!_pinnedDelegates.TryGetValue(del, out var handle))
        {
            handle = GCHandle.Alloc(del);
            _pinnedDelegates.Add(del, handle);
        }

        return Marshal.GetFunctionPointerForDelegate(del);
    }

    public void UnpinDelegate<TDelegate>(TDelegate del)
        where TDelegate : Delegate
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(PinnedDelegateStore));

        if (_pinnedDelegates.TryGetValue(del, out var handle))
        {
            handle.Free();
            _pinnedDelegates.Remove(del);
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _disposed = true;

        foreach (var handle in _pinnedDelegates)
        {
            handle.Value.Free();
        }

        _pinnedDelegates.Clear();
    }

    private sealed class ByInstance : IEqualityComparer<Delegate>
    {
        public static readonly ByInstance Comparer = new();

        public bool Equals(Delegate? x, Delegate? y) => ReferenceEquals(x, y);

        public int GetHashCode(Delegate obj) => RuntimeHelpers.GetHashCode(obj);
    }

    // Reports an owner that never disposed this; it frees nothing, since that is Dispose's job.
    ~PinnedDelegateStore()
    {
        if (!_disposed)
            _logger.LogError("{Type} was not disposed", nameof(PinnedDelegateStore));
    }
}