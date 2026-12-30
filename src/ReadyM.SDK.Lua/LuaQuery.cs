using Neo.IronLua;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Lua;

/// <summary>A query a script loops over. It runs when a loop starts, so one kept is run again by the next loop.</summary>
internal sealed class LuaQuery(ILuaEntities entities, IReadOnlyList<Type> shapes, Scope? scope, DimensionId? dimension) : LuaTable
{
    private IEnumerator<object?[]>? _walk;

    public bool Matches(Type[] expected) => scope is null && dimension is null &&
        entities.Base is IChunkQueryProvider && shapes.SequenceEqual(expected);

    public ChunkQuery<TView> Views<TView>() where TView : IArchetypeChunkView<TView>, allows ref struct
        => ((IChunkQueryProvider)entities.Base).QueryViews<TView>();

    public LuaQuery InScope(Scope within) => Narrowed(within, null);

    public LuaQuery InDimension(DimensionId inside) => Narrowed(null, inside);

    /// <summary>What Lua's for calls for each turn, with nil for the last value the first time.</summary>
    protected override LuaResult OnCall(object[] args)
    {
        if (args.Length < 2 || args[1] is null || _walk is null)
            _walk = Found().GetEnumerator();
        if (_walk.MoveNext())
            return new LuaResult(_walk.Current);

        _walk = null;
        return new LuaResult([null]);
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

    private IEnumerable<object?[]> Found() => LuaGenerics.Query(entities, shapes[0], scope, dimension)
        .Select(entity => shapes.Skip(1).Select(other => LuaGenerics.As(entity, other)).Prepend(entity).ToArray())
        .Where(found => !found.Contains(null))
        .Select(found => found.Select(LuaValues.ToLua).ToArray())
        .ToList();
}
