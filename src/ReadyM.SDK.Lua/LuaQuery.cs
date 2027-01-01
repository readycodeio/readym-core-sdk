using System.Collections;
using System.ComponentModel;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Lua;

/// <summary>Dynamic callers enumerate a snapshot of matching entity handles.
/// Each cursor owns its membership, so a loop can create entities or start another traversal.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class LuaQuery(ILuaEntities entities, IReadOnlyList<Type> shapes, Scope? scope, DimensionId? dimension) : IEnumerable
{
    public LuaQuery InScope(object within) => Narrowed(Narrowing<Scope>(within, nameof(InScope)), null);

    public LuaQuery InDimension(DimensionId inside) => Narrowed(null, inside);

    public IEnumerator GetEnumerator()
    {
        var rows = LuaGenerics.Query(entities, shapes[0], scope, dimension);
        LuaGenerics.Projection[] others = shapes.Count == 1 ? [] : [.. shapes.Skip(1).Select(LuaGenerics.Project)];
        if (others.Length != 0)
            rows.RemoveAll(row =>
            {
                var handle = ((IArchetypeQueryable)row).Handle;
                foreach (var other in others)
                    if (!handle.Has(other.Components))
                        return true;
                return false;
            });

        return Walk(rows, others);
    }

    private static IEnumerator Walk(List<object> rows, LuaGenerics.Projection[] others)
    {
        foreach (var row in rows)
        {
            // The tuple's public signature must not expose the internal SDK adapter.
            object first = new LuaObject(row);
            if (others.Length == 0)
            {
                yield return first;
                continue;
            }

            var handle = ((IArchetypeQueryable)row).Handle;
            object Next(int i) => others[i].Wrap(handle);
            yield return others.Length switch
            {
                1 => (first, Next(0)),
                2 => (first, Next(0), Next(1)),
                3 => (first, Next(0), Next(1), Next(2)),
                4 => (first, Next(0), Next(1), Next(2), Next(3)),
                5 => (first, Next(0), Next(1), Next(2), Next(3), Next(4)),
                _ => throw new ArgumentException("Query accepts up to six shapes.")
            };
        }
    }

    private static T Narrowing<T>(object? value, string by) where T : struct
        => value is not null && LuaValues.TryConvert(value, typeof(T), out var converted)
            ? (T)converted!
            : throw new ArgumentException($"{by} takes a {typeof(T).Name}, got {LuaValues.Shown(value)}");

    private LuaQuery Narrowed(Scope? within, DimensionId? inside) => scope is null && dimension is null
        ? new LuaQuery(entities, shapes, within, inside)
        : throw new InvalidOperationException("A query is narrowed once, to a scope or to a dimension");
}
