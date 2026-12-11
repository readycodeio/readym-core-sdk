using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ReadyM.Api.Interop;

internal class PinnedDelegateStore : IDisposable
{
    // By instance: two delegates to the same method are equal, yet each has its own function pointer to keep alive.
    private readonly Dictionary<Delegate, GCHandle> _pinnedDelegates = new(ByInstance.Comparer);

    public IntPtr PinDelegate<TDelegate>(TDelegate del)
        where TDelegate : Delegate
    {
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
        if (_pinnedDelegates.TryGetValue(del, out var handle))
        {
            handle.Free();
            _pinnedDelegates.Remove(del);
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);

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

    ~PinnedDelegateStore()
    {
        Console.WriteLine("Warning: PinnedDelegateStore was not disposed properly. This may lead to memory leaks.");
        Dispose();
    }
}