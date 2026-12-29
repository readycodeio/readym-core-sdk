using System.Linq.Expressions;
using Neo.IronLua;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Lua;

/// <summary>Resolve the view types once at compile time. The actual query still decides whether they apply.</summary>
internal sealed class LuaQueryBinding(LuaTypes types, LuaMod mod)
{
    private static Type RowOf(Type[] views) => views.Length switch
    {
        1 => views[0],
        2 => typeof(ChunkViews<,>).MakeGenericType(views),
        3 => typeof(ChunkViews<,,>).MakeGenericType(views),
        4 => typeof(ChunkViews<,,,>).MakeGenericType(views),
        5 => typeof(ChunkViews<,,,,>).MakeGenericType(views),
        6 => typeof(ChunkViews<,,,,,>).MakeGenericType(views),
        _ => throw new ArgumentOutOfRangeException(nameof(views)),
    };

    internal LuaIterationBinding? Bind(string member, string[] names, Expression source)
    {
        if (member != "Query" || names.Length is < 1 or > 6)
            return null;

        var shapes = new Type[names.Length];
        var views = new Type[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            Type? shape;
            try
            {
                shape = mod.Declared.FirstOrDefault(d => d.Name == names[i])?.Type ?? types.Find(names[i])?.Type;
            }
            catch (InvalidOperationException)
            {
                // A local can disambiguate a name shared by two SDK assemblies.
                return null;
            }

            if (shape is null || !shape.IsAssignableTo(i == 0 ? typeof(IArchetypeQueryable) : typeof(IArchetypeMixin))
                || shape.Assembly.GetType(shape.FullName + "View") is not { IsVisible: true, IsByRefLike: true } view
                || !typeof(IBoxable).IsAssignableFrom(view)
                || !view.GetInterfaces().Any(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IArchetypeChunkView<>)
                    && t.GenericTypeArguments[0] == view))
                return null;
            shapes[i] = shape;
            views[i] = view;
        }

        var row = RowOf(views);
        var query = Expression.Convert(source, typeof(LuaQuery));
        var match = Expression.AndAlso(Expression.TypeIs(source, typeof(LuaQuery)),
            Expression.Call(query, nameof(LuaQuery.Matches), null, Expression.Constant(shapes)));
        return new LuaIterationBinding(match, Expression.Call(query, nameof(LuaQuery.Views), [row]),
            handle => Expression.Call(typeof(LuaValues), nameof(LuaValues.ToLua), null, handle));
    }
}
