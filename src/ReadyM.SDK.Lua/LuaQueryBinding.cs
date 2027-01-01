using System.Reflection;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Lua;

/// <summary>Close the SDK's Chunks method for a query known at compile time.</summary>
/// <remarks>Lua can request combinations that the C# source generator has never seen.
/// Both full and scoped queries use the same view enumerators as C#.</remarks>
internal static class LuaQueryBinding
{
    private static bool IsViewEnumerator(Type type)
        => type == typeof(ChunkQuery<>.Enumerator) || type == typeof(ScopedViewEnumerator<>);

    internal static MethodInfo? Enumerator(Type source)
    {
        if (!source.IsConstructedGenericType ||
            source.GetMethod("Chunks", 1, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
                is not { IsGenericMethodDefinition: true, ReturnType.IsGenericType: true } chunks ||
            !IsViewEnumerator(chunks.ReturnType.GetGenericTypeDefinition()))
            return null;

        var shapes = source.GenericTypeArguments;
        var views = new Type[shapes.Length];
        for (var i = 0; i < shapes.Length; i++)
        {
            var shape = shapes[i];
            if (shape.Assembly.GetType(shape.FullName + "View") is not { IsVisible: true, IsByRefLike: true } view ||
                !typeof(IArchetypeChunkView<>).MakeGenericType(view).IsAssignableFrom(view))
                return null;
            views[i] = view;
        }

        var row = views.Length switch
        {
            1 => views[0],
            2 => typeof(ChunkViews<,>).MakeGenericType(views),
            3 => typeof(ChunkViews<,,>).MakeGenericType(views),
            4 => typeof(ChunkViews<,,,>).MakeGenericType(views),
            5 => typeof(ChunkViews<,,,,>).MakeGenericType(views),
            6 => typeof(ChunkViews<,,,,,>).MakeGenericType(views),
            _ => null
        };
        return row == null ? null : chunks.MakeGenericMethod(row);
    }
}
