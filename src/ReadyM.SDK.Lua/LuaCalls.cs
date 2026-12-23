using System.Collections.Concurrent;
using System.Reflection;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

/// <summary>What a built mod's assembly gives its script of its own side's entities.</summary>
public interface ILuaEntities
{
    IEntitiesBase Base { get; }

    /// <summary>
    /// Every entity of the shape, or those in one scope or one dimension, collected first, so the script may change what
    /// it likes while it walks them.
    /// </summary>
    List<object> Query<T>(Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable;
}

/// <summary>The SDK's generic methods for a script, which has a type as a value: one compiled delegate per type.</summary>
internal static class LuaGenerics
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> Casts = new();
    private static readonly ConcurrentDictionary<Type, Action<INetworkedEvents, LuaTable>> Raises = new();

    private static readonly ConcurrentDictionary<Type, Func<ILuaEntities, Scope?, DimensionId?, List<object>>> Queries = new();

    public static List<object> Query(ILuaEntities entities, Type type, Scope? scope, DimensionId? dimension)
        => Queries.GetOrAdd(type, static to => Bind<Func<ILuaEntities, Scope?, DimensionId?, List<object>>>(nameof(QueryShape), to))(entities, scope, dimension);

    /// <summary>The entity as another shape, or nil when it is not one.</summary>
    public static object? As(object shape, Type type)
        => Casts.GetOrAdd(type, static to => Bind<Func<object, object?>>(nameof(AsShape), to))(shape);

    public static void Raise(INetworkedEvents events, Type type, LuaTable values)
        => Raises.GetOrAdd(type, static to => Bind<Action<INetworkedEvents, LuaTable>>(nameof(RaiseEvent), to))(events, values);

    /// <summary>The mod's handlers for one event, in the container.</summary>
    public static ILuaEventHandlers RegisterHandlers<TMod>(IDependencyRegistrar services, Type networkEvent, LuaMod mod)
        => Bind<Func<IDependencyRegistrar, LuaMod, ILuaEventHandlers>>(nameof(RegisterEventHandlers), networkEvent, typeof(TMod))(services, mod);

    private static ILuaEventHandlers RegisterEventHandlers<T, TMod>(IDependencyRegistrar services, LuaMod mod) where T : struct, INetworkedEvent
    {
        var handlers = new LuaEventHandlers<T, TMod>(mod);
        services.RegisterSingleton<INetworkedEventHandlers<T>, LuaEventHandlers<T, TMod>>(handlers);
        return handlers;
    }

    private static T Bind<T>(string method, params Type[] types) where T : Delegate
        => typeof(LuaGenerics).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(types).CreateDelegate<T>();

    private static object? AsShape<T>(object shape) where T : struct, IArchetypeQueryable
        => shape is IArchetypeQueryable entity && entity.Handle.TryAs(out T found) ? found : null;

    private static void RaiseEvent<T>(INetworkedEvents events, LuaTable values) where T : struct, INetworkedEvent
        => events.Raise((T)LuaValues.FromTable(values, typeof(T)));

    private static List<object> QueryShape<T>(ILuaEntities entities, Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable
        => entities.Query<T>(scope, dimension);
}
