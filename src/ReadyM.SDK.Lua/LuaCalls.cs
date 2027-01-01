using System.Collections.Concurrent;
using System.Reflection;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

/// <summary>The SDK's generic methods for a script, which has a type as a value: one compiled delegate per type.</summary>
internal static class LuaGenerics
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> Casts = new();

    /// <summary>The entity as another shape, or nil when it is not one.</summary>
    public static object? As(object shape, Type type)
        => Casts.GetOrAdd(type, static to => Bind<Func<object, object?>>(nameof(AsShape), to))(shape);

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
        => shape is EntityHandle handle ? handle.TryAs(out T direct) ? direct : null
            : shape is IArchetypeQueryable entity && entity.Handle.TryAs(out T found) ? found : null;
}
