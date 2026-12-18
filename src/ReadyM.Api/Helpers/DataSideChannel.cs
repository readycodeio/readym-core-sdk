using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Interop.Registry;
using ReadyM.Api.Mapping;

namespace ReadyM.Api.Helpers;

/// <summary>An interop event's id is its index in the native registry's GetComponentTypes(), the number the C++ side set as T::Id.</summary>
internal sealed class DataSideChannel(INativeComponentRegistry native)
{
    // Per-scope-type cache of what the closed scope type alone says about its event
    private static class ScopeInfo<TScope> where TScope : struct, IPropagationScope
    {
        // ReSharper disable StaticMemberInGenericType
        public static readonly PropagationDirection Direction;
        public static readonly bool IsInterop;
        public static readonly Type EventType;
        // ReSharper restore StaticMemberInGenericType

        static ScopeInfo()
        {
            var scope = default(TScope);
            Direction = scope.Direction;
            EventType = scope.EventType;
            IsInterop = typeof(IInteropType).IsAssignableFrom(EventType);
        }
    }

    // Each native component's index in GetComponentTypes(), which is its id
    private readonly Dictionary<Type, int> _interopIds = native.GetComponentTypes()
        .Select((type, index) => (type, index))
        .ToDictionary(entry => entry.type, entry => entry.index);

    private sealed class Entry
    {
        public bool IsSet;
    }

    internal sealed class ThreadEntry
    {
        // Managed-only events: keyed by (direction, Type).
        private readonly Dictionary<(PropagationDirection, Type), Entry> _managedEntries = new();

        // Interop events: keyed by (direction, int). Reachable from both managed
        // and native sides; this is the dict the C++ callbacks see.
        private readonly Dictionary<(PropagationDirection, int), Entry> _interopEntries = new();

        public void PushManaged(PropagationDirection direction, Type eventType)
        {
            var key = (direction, eventType);
            if (!_managedEntries.TryGetValue(key, out var entry))
            {
                entry = new Entry();
                _managedEntries.Add(key, entry);
            }

            if (entry.IsSet)
                throw new InvalidOperationException($"Data of direction {direction} and event type {eventType} is already set in the side channel.");

            entry.IsSet = true;
        }

        public void PopManaged(PropagationDirection direction, Type eventType)
        {
            var key = (direction, eventType);
            if (!_managedEntries.TryGetValue(key, out var entry) || !entry.IsSet)
                throw new InvalidOperationException($"Data of direction {direction} and event type {eventType} is not set in the side channel.");

            entry.IsSet = false;
        }

        public bool HasManaged(PropagationDirection direction, Type eventType)
            => _managedEntries.TryGetValue((direction, eventType), out var entry) && entry.IsSet;

        public void PushInterop(PropagationDirection direction, int eventId)
        {
            var key = (direction, eventId);
            if (!_interopEntries.TryGetValue(key, out var entry))
            {
                entry = new Entry();
                _interopEntries.Add(key, entry);
            }

            if (entry.IsSet)
                throw new InvalidOperationException($"Data of direction {direction} and eventId {eventId} is already set in the side channel.");

            entry.IsSet = true;
        }

        public void PopInterop(PropagationDirection direction, int eventId)
        {
            var key = (direction, eventId);
            if (!_interopEntries.TryGetValue(key, out var entry) || !entry.IsSet)
                throw new InvalidOperationException($"Data of direction {direction} and eventId {eventId} is not set in the side channel.");

            entry.IsSet = false;
        }

        public bool HasInterop(PropagationDirection direction, int eventId)
            => _interopEntries.TryGetValue((direction, eventId), out var entry) && entry.IsSet;
    }

    internal readonly ref struct Scope<TScope> : IDisposable
        where TScope : struct, IPropagationScope
    {
        private readonly ThreadEntry _threadEntry;
        private readonly int _interopId;

        internal Scope(ThreadEntry threadEntry, int interopId)
        {
            _threadEntry = threadEntry;
            _interopId = interopId;
            if (ScopeInfo<TScope>.IsInterop)
                _threadEntry.PushInterop(ScopeInfo<TScope>.Direction, interopId);
            else
                _threadEntry.PushManaged(ScopeInfo<TScope>.Direction, ScopeInfo<TScope>.EventType);
        }

        public void Dispose()
        {
            if (ScopeInfo<TScope>.IsInterop)
                _threadEntry.PopInterop(ScopeInfo<TScope>.Direction, _interopId);
            else
                _threadEntry.PopManaged(ScopeInfo<TScope>.Direction, ScopeInfo<TScope>.EventType);
        }
    }

    private readonly ThreadLocal<ThreadEntry> _threadEntries = new(() => new ThreadEntry());

    // ----- Managed API -----

    internal Scope<TScope> PushScope<TScope>() where TScope : struct, IPropagationScope
        => new(_threadEntries.Value!, InteropIdOf<TScope>());

    internal bool HasData<TScope>() where TScope : struct, IPropagationScope
    {
        var entry = _threadEntries.Value!;
        return ScopeInfo<TScope>.IsInterop
            ? entry.HasInterop(ScopeInfo<TScope>.Direction, InteropIdOf<TScope>())
            : entry.HasManaged(ScopeInfo<TScope>.Direction, ScopeInfo<TScope>.EventType);
    }

    /// <exception cref="InvalidOperationException">The scope's event is an [InteropType] the native registry does not hold.</exception>
    private int InteropIdOf<TScope>() where TScope : struct, IPropagationScope
    {
        if (!ScopeInfo<TScope>.IsInterop)
            return 0;

        return _interopIds.TryGetValue(ScopeInfo<TScope>.EventType, out var id)
            ? id
            : throw new InvalidOperationException(
                $"{ScopeInfo<TScope>.EventType.FullName} is an [InteropType] the native component registry does not hold, so it has no id.");
    }

    // ----- Unmanaged API (C++-facing) -----
    // Only interop events are addressable from here; managed-only events live
    // in a separate keyspace the native side cannot reach.

    internal readonly struct NativeScope : IDisposable
    {
        private readonly DataSideChannel channel;
        private readonly PropagationDirection direction;
        private readonly int eventId;

        internal NativeScope(DataSideChannel channel, PropagationDirection direction, int eventId)
        {
            this.channel = channel;
            this.direction = direction;
            this.eventId = eventId;

            channel._threadEntries.Value!.PushInterop(direction, eventId);
        }

        public void Dispose()
        {
            channel._threadEntries.Value!.PopInterop(direction, eventId);
        }
    }

    internal NativeScope PushScope(PropagationDirection direction, int eventId) 
        => new(this, direction, eventId);

    internal bool HasData(PropagationDirection direction, int eventId)
        => _threadEntries.Value!.HasInterop(direction, eventId);
}