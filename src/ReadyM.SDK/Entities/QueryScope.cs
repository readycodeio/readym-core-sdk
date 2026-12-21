using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using ReadyM.SDK.Exceptions;

namespace ReadyM.SDK.Entities;

/// <summary>
/// Collects entity deletions during a walk by view (a plain foreach over a query), so they can be deferred to after the
/// loop ends.
/// </summary>
/// <remarks>
/// Deleting entities inside a walk by view works, with an attempt to reference a deleted entity throwing. Creating new
/// entities is refused, since it may resize the underlying array, thus invalidating the chunk the loop is reading.
/// A walk by entity (<c>.Entities()</c>) does not open the scope, so neither rule applies to its body, unless it runs
/// inside a walk by view, whose scope is still open.
/// </remarks>
internal struct QueryScope()
{
    private int _count;
    private int _depth;

    /// <summary>
    /// Set while the deletions collected during a query are being applied. They are no longer
    /// pending by then and a delete handler has to be able to read the entity.
    /// </summary>
    private bool _draining;

    internal HashSet<RawEntity> Pending { get; } = [];
    internal readonly bool InQuery => _depth > 0;

    /// <summary>The count is the whole fast path; the lookup is kept out of line behind it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsPending(RawEntity rawEntity) => !_draining && _count > 0 && Contains(rawEntity);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private readonly bool Contains(RawEntity rawEntity) => Pending.Contains(rawEntity);

    internal void Enter() => _depth++;

    /// <summary>True when the outermost query just ended with deletes to apply.</summary>
    internal bool Leave() => --_depth == 0 && _count > 0;

    /// <summary>False when the entity was already asked for.</summary>
    internal bool Mark(RawEntity rawEntity)
    {
        if (!Pending.Add(rawEntity))
            return false;

        _count++;
        return true;
    }

    internal void BeginDrain() => _draining = true;

    internal void Clear()
    {
        Pending.Clear();
        _count = 0;
        _draining = false;
    }

    internal readonly void RefuseIfInQuery(string what)
    {
        if (_depth > 0)
            throw new StructuralChangeInQueryException(what);
    }
}