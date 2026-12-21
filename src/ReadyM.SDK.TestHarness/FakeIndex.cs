using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;

namespace ReadyM.SDK.TestHarness;

/// <summary>The index the relay keeps for a component it owns, as the harness has to model it.</summary>
internal abstract class FakeIndex
{
    internal abstract object Read(IntPtr data);

    internal abstract void Remember(object component, RawEntity entity);

    internal abstract void Forget(object component, RawEntity entity);

    internal abstract bool TryFind(IntPtr value, out RawEntity entity);

    internal abstract void FindAll(IntPtr value, List<RawEntity> into);
}

internal sealed class FakeIndex<T, TValue> : FakeIndex
    where T : struct, IIndexedComponent<TValue>
    where TValue : unmanaged
{
    private readonly Dictionary<TValue, RawEntity> _byValue = new();
    private readonly Dictionary<TValue, List<RawEntity>> _allByValue = new();

    internal override unsafe object Read(IntPtr data) => Unsafe.Read<T>((void*)data);

    internal override void Remember(object component, RawEntity entity)
    {
        var key = ((T)component).GetIndexedValue();
        _byValue[key] = entity;

        if (!_allByValue.TryGetValue(key, out var holders))
            _allByValue[key] = holders = [];

        if (!holders.Contains(entity))
            holders.Add(entity);
    }

    internal override void Forget(object component, RawEntity entity)
    {
        var key = ((T)component).GetIndexedValue();

        if (_byValue.TryGetValue(key, out var found) && found == entity)
            _byValue.Remove(key);

        if (_allByValue.TryGetValue(key, out var holders))
            holders.Remove(entity);
    }

    internal override unsafe void FindAll(IntPtr value, List<RawEntity> into)
    {
        if (_allByValue.TryGetValue(Unsafe.Read<TValue>((void*)value), out var holders))
            into.AddRange(holders);
    }

    internal override unsafe bool TryFind(IntPtr value, out RawEntity entity)
        => _byValue.TryGetValue(Unsafe.Read<TValue>((void*)value), out entity);
}
