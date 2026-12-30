using System.Collections;
using Neo.IronLua;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Lua;

/// <summary>A query a script loops over. It runs when a loop starts, so one kept is run again by the next loop.</summary>
internal sealed class LuaQuery(ILuaEntities entities, IReadOnlyList<Type> shapes, Scope? scope, DimensionId? dimension) : LuaTable, ILuaEnumerable
{
    public bool Matches(Type[] expected) => scope is null && dimension is null &&
        entities.Base is IChunkQueryProvider && shapes.SequenceEqual(expected);

    public ChunkQuery<TView> Views<TView>() where TView : IArchetypeChunkView<TView>, allows ref struct
        => ((IChunkQueryProvider)entities.Base).QueryViews<TView>();

    public LuaQuery InScope(Scope within) => Narrowed(within, null);

    public LuaQuery InDimension(DimensionId inside) => Narrowed(null, inside);

    IEnumerator IEnumerable.GetEnumerator()
    {
        // Query already collected the handles. Only a multi-shape query has more matches
        // to capture before the loop body can create or delete entities.
        var rows = LuaGenerics.Query(entities, shapes[0], scope, dimension);
        if (shapes.Count == 1)
            return rows.Select(row => new LuaResult(LuaValues.ToLua(row))).GetEnumerator();

        return rows.Select(entity => shapes.Skip(1).Select(other => LuaGenerics.As(entity, other)).Prepend(entity).ToArray())
            .Where(found => !found.Contains(null))
            .Select(found => new LuaResult([.. found.Select(LuaValues.ToLua)]))
            .ToList().GetEnumerator();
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
