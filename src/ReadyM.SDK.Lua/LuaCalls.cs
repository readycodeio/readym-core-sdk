using System.Collections.Concurrent;
using System.Reflection;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

/// <summary>A script's functions as delegates. A Lua function takes the arguments it names and no others.</summary>
internal static class LuaCalls
{
    /// <summary>With the function's first result, which only a filter has a use for.</summary>
    public static Func<object, EventContext, object?> Handler(object function) => function switch
    {
        Func<object, object, LuaResult> two => (e, context) => two(e, context)?[0],
        Func<object, LuaResult> one => (e, _) => one(e)?[0],
        Func<LuaResult> none => (_, _) => none()?[0],
        _ => (e, context) => new LuaResult(Neo.IronLua.Lua.RtInvoke(function, e, context))[0],
    };

    /// <summary>A function that takes the frame's time, or nothing.</summary>
    public static Action<object> Update(object function) => function switch
    {
        Func<object, LuaResult> one => time => one(time),
        Func<LuaResult> none => _ => none(),
        _ => time => Neo.IronLua.Lua.RtInvoke(function, time),
    };
}

/// <summary>What a built mod's assembly gives its script of its own side's entities.</summary>
public interface ILuaEntities
{
    IEntitiesBase Base { get; }

    /// <summary>
    /// Every entity of the shape, or those in one scope or one dimension, collected first, so the script may change what
    /// it likes while it walks them.
    /// </summary>
    List<object> Query<T>(Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable;

    bool Delete<T>(T shape) where T : struct, IArchetypeQueryable;
}

/// <summary>The SDK's generic methods for a script, which has a type as a value: one compiled delegate per type.</summary>
internal static class LuaGenerics
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> Casts = new();
    private static readonly ConcurrentDictionary<Type, Action<INetworkedEvents, LuaTable, LuaMod>> Raises = new();
    private static readonly ConcurrentDictionary<Type, Func<IDependencyResolver, object>> Resolves = new();

    private static readonly ConcurrentDictionary<Type, Func<ILuaEntities, Scope?, DimensionId?, List<object>>> Queries = new();
    private static readonly ConcurrentDictionary<Type, Func<ILuaEntities, object, bool>> Deletes = new();

    public static List<object> Query(ILuaEntities entities, Type type, Scope? scope, DimensionId? dimension)
        => Queries.GetOrAdd(type, static to => Bind<Func<ILuaEntities, Scope?, DimensionId?, List<object>>>(nameof(QueryShape), to))(entities, scope, dimension);

    public static bool Delete(ILuaEntities entities, object shape)
        => Deletes.GetOrAdd(shape.GetType(), static to => Bind<Func<ILuaEntities, object, bool>>(nameof(DeleteShape), to))(entities, shape);

    /// <summary>
    /// The value with the table's members set: a copy of a struct, or the object itself. A script cannot set a member of
    /// a struct it holds, since what it holds is boxed.
    /// </summary>
    public static object With(object value, LuaTable changes, LuaMod mod)
    {
        var copy = System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value)!;
        foreach (var (name, change) in changes.Members)
        {
            var member = (MemberInfo?)copy.GetType().GetProperty(name) ?? copy.GetType().GetField(name)
                ?? throw new ArgumentException($"{copy.GetType().Name} has no member {name}");
            var type = member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;
            if (LuaConvert.Convert(change, type, mod, out var converted) is null)
                throw new ArgumentException($"{copy.GetType().Name}.{name} is a {type.Name}, got {change ?? "nil"}");

            if (member is PropertyInfo settable)
                settable.SetValue(copy, converted);
            else
                ((FieldInfo)member).SetValue(copy, converted);
        }

        return copy;
    }

    /// <summary>The entity as another shape, or nil when it is not one.</summary>
    public static object? As(object shape, Type type)
        => Casts.GetOrAdd(type, static to => Bind<Func<object, object?>>(nameof(AsShape), to))(shape);

    public static void Raise(INetworkedEvents events, Type type, LuaTable values, LuaMod mod)
        => Raises.GetOrAdd(type, static to => Bind<Action<INetworkedEvents, LuaTable, LuaMod>>(nameof(RaiseEvent), to))(events, values, mod);

    public static object Resolve(IDependencyResolver services, Type type)
        => Resolves.GetOrAdd(type, static to => Bind<Func<IDependencyResolver, object>>(nameof(ResolveService), to))(services);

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

    private static object ResolveService<T>(IDependencyResolver services) => services.Resolve<T>()!;

    private static void RaiseEvent<T>(INetworkedEvents events, LuaTable values, LuaMod mod) where T : struct, INetworkedEvent
        => events.Raise((T)With(default(T), values, mod));

    private static List<object> QueryShape<T>(ILuaEntities entities, Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable
        => entities.Query<T>(scope, dimension);

    private static bool DeleteShape<T>(ILuaEntities entities, object shape) where T : struct, IArchetypeQueryable => entities.Delete((T)shape);
}
