using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Tests.Benchmarks;

/// <summary>
/// A query's current entity as one object that moves, written by hand as a generator would write it from the shape.
/// </summary>
/// <remarks>
/// What a chunk view is for C#, for a language that cannot hold a ref struct: a class, so it is never boxed and one is
/// enough for the whole query. It keeps each column's heap or address, not a reference into it, so the memory may move
/// between two reads.
/// </remarks>
public sealed class HeroRow : IEnumerable, IEnumerator, IDisposable
{
    private readonly IChunkSource _source;
    private readonly ComponentSet _components;
    private ChunkBuffer? _buffer;
    private Column _stamina, _armor, _speed, _purse, _morale;
    private int _chunk, _index, _count;

    internal HeroRow(IChunkSource source, ComponentSet components) => (_source, _components) = (source, components);

    public float Endurance
    {
        get => _stamina.At<StaminaComponent>(_index).endurance;
        set => _stamina.At<StaminaComponent>(_index).endurance = value;
    }

    public int Rating => _armor.At<ArmorComponent>(_index).rating;

    public float Pace => _speed.At<SpeedComponent>(_index).pace;

    public int Gold => _purse.At<PurseComponent>(_index).gold;

    public float Spirit => _morale.At<MoraleComponent>(_index).spirit;

    /// <summary>Starts the walk over. The query stays open until Dispose.</summary>
    public HeroRow GetEnumerator()
    {
        _source.EnterQuery();
        _buffer = _source.Collect(_components);
        (_chunk, _index, _count) = (-1, 0, 0);
        return this;
    }

    public HeroRow Current => this;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < _count || NextChunk();

    private bool NextChunk()
    {
        while (++_chunk < _buffer!.ChunkCount)
        {
            if ((_count = _buffer.CountOf(_chunk)) == 0)
                continue;

            var slots = _buffer.SlotsOf(_chunk);
            _stamina = new Column(slots[Stamina]);
            _armor = new Column(slots[Armor]);
            _speed = new Column(slots[Speed]);
            _purse = new Column(slots[Purse]);
            _morale = new Column(slots[Morale]);
            _index = 0;
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_buffer is not { } buffer)
            return;

        _buffer = null;
        buffer.Return();
        _source.LeaveQuery();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    object IEnumerator.Current => this;

    void IEnumerator.Reset() => throw new NotSupportedException();

    // Where each component is in the shape's set, found once
    private static readonly int Stamina = IndexOf<StaminaComponent>(), Armor = IndexOf<ArmorComponent>(),
        Speed = IndexOf<SpeedComponent>(), Purse = IndexOf<PurseComponent>(), Morale = IndexOf<MoraleComponent>();

    private static int IndexOf<T>()
    {
        var types = ((IArchetypeQueryable)default(Hero)).Components.Types;
        for (var i = 0; i < types.Length; i++)
            if (types[i] == typeof(T))
                return i;
        throw new InvalidOperationException($"Hero has no {typeof(T).Name}");
    }

    /// <summary>One component's run of a chunk: an array of the managed side's, or memory of the relay's.</summary>
    private readonly unsafe struct Column(in ChunkSlot slot)
    {
        private readonly Array? _heap = slot.Heap;
        private readonly nint _data = slot.Data;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref T At<T>(int index) where T : struct
            => ref _heap is null
                ? ref Unsafe.Add(ref Unsafe.AsRef<T>((void*)_data), index)
                : ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Unsafe.As<T[]>(_heap)), index);
    }
}
