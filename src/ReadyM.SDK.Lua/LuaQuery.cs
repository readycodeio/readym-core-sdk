using System.Collections;
using Neo.IronLua;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Lua;

/// <summary>A query a script loops over. It runs when a loop starts, so one kept is run again by the next loop.</summary>
internal sealed class LuaQuery(ILuaEntities entities, IReadOnlyList<Type> shapes, Scope? scope, DimensionId? dimension) : LuaTable, ILuaRowEnumerable
{
    public bool Matches(Type[] expected) => scope is null && dimension is null &&
        entities.Base is IChunkQueryProvider && shapes.SequenceEqual(expected);

    public ChunkQuery<TView> Views<TView>() where TView : IArchetypeChunkView<TView>, allows ref struct
        => ((IChunkQueryProvider)entities.Base).QueryViews<TView>();

    public LuaQuery InScope(Scope within) => Narrowed(within, null);

    public LuaQuery InDimension(DimensionId inside) => Narrowed(null, inside);

    IEnumerator IEnumerable.GetEnumerator() => Snapshot(reuseResult: false);

    IEnumerator<LuaResult> ILuaRowEnumerable.GetLuaRows() => Snapshot(reuseResult: true);

    private IEnumerator<LuaResult> Snapshot(bool reuseResult)
    {
        var rows = LuaGenerics.Query(entities, shapes[0], scope, dimension);
        LuaGenerics.Projection[] others = shapes.Count == 1 ? [] : [.. shapes.Skip(1).Select(LuaGenerics.Project)];
        // Freeze membership before any script can change the world. The handles themselves
        // stay live, so construct secondary shapes only for rows the loop actually visits.
        if (others.Length != 0)
            rows.RemoveAll(row =>
            {
                var handle = ((IArchetypeQueryable)row).Handle;
                foreach (var other in others)
                    if (!handle.Has(other.Components))
                        return true;
                return false;
            });

        return Walk(rows, others, reuseResult);
    }

    private static IEnumerator<LuaResult> Walk(List<object> rows, LuaGenerics.Projection[] others, bool reuseResult)
    {
        var result = new LuaResult(new object[1 + others.Length]);
        var slots = result.Values;
        foreach (var row in rows)
        {
            slots[0] = new LuaObject(row);
            if (others.Length != 0)
            {
                var handle = ((IArchetypeQueryable)row).Handle;
                for (var i = 0; i < others.Length; i++)
                    slots[i + 1] = others[i].Wrap(handle);
            }

            // Only Lua copies the slots before advancing. CLR callers can retain the result itself.
            yield return reuseResult ? result : new LuaResult(slots);
        }
    }

    protected override object OnIndex(object key) => key switch
    {
        nameof(InScope) => new Func<object, object?, LuaQuery>((_, within) => InScope(Narrowing<Scope>(within, key))),
        nameof(InDimension) => new Func<object, object?, LuaQuery>((_, inside) => InDimension(Narrowing<DimensionId>(inside, key))),
        _ => throw new MissingMemberException($"A query has no {key}{LuaNames.Closest(key as string, [nameof(InScope), nameof(InDimension)])}"),
    };

    private static T Narrowing<T>(object? value, object by) where T : struct
        => value is not null && LuaValues.TryConvert(value, typeof(T), out var converted)
            ? (T)converted!
            : throw new ArgumentException($"{by} takes a {typeof(T).Name}, got {LuaValues.Shown(value)}");

    private LuaQuery Narrowed(Scope? within, DimensionId? inside) => scope is null && dimension is null
        ? new LuaQuery(entities, shapes, within, inside)
        : throw new InvalidOperationException("A query is narrowed once, to a scope or to a dimension");
}
