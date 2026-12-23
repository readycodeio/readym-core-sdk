using System.Collections.Concurrent;
using System.Reflection;
using Neo.IronLua;
using ReadyM.Api.DI;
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

    /// <summary>What Lua's own for takes: a function that gives the next one, then nil.</summary>
    public static Func<object?, object?, object?> Iterator(List<object> found)
    {
        var next = 0;
        return (_, _) => next < found.Count ? found[next++] : null;
    }

    /// <summary>A function that takes the frame's time, or nothing.</summary>
    public static Action<object> Update(object function) => function switch
    {
        Func<object, LuaResult> one => time => one(time),
        Func<LuaResult> none => _ => none(),
        _ => time => Neo.IronLua.Lua.RtInvoke(function, time),
    };

    public static Action Plain(object function) => function is Func<LuaResult> none
        ? () => none()
        : () => Neo.IronLua.Lua.RtInvoke(function);
}

/// <summary>What a built mod's assembly gives its script of its own side's entities.</summary>
public interface ILuaEntities
{
    IEntitiesBase Base { get; }

    /// <summary>Every entity of the shape, collected first, so the script may change what it likes while it walks them.</summary>
    List<object> Query<T>() where T : struct, IArchetypeQueryable;

    bool Delete<T>(T shape) where T : struct, IArchetypeQueryable;
}

/// <summary>The SDK's generic methods for a script, which has a type as a value: one compiled delegate per type.</summary>
internal static class LuaGenerics
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> Casts = new();
    private static readonly ConcurrentDictionary<Type, Action<INetworkedEvents, LuaTable>> Raises = new();
    private static readonly ConcurrentDictionary<Type, Func<IDependencyResolver, object>> Resolves = new();

    private static readonly ConcurrentDictionary<Type, Func<ILuaEntities, List<object>>> Queries = new();
    private static readonly ConcurrentDictionary<Type, Func<ILuaEntities, object>> Creates = new();
    private static readonly ConcurrentDictionary<Type, Func<ILuaEntities, object, bool>> Deletes = new();

    public static List<object> Query(ILuaEntities entities, Type type)
        => Queries.GetOrAdd(type, static to => Bind<Func<ILuaEntities, List<object>>>(nameof(QueryShape), to))(entities);

    public static object Create(ILuaEntities entities, Type type)
        => Creates.GetOrAdd(type, static to => Bind<Func<ILuaEntities, object>>(nameof(CreateShape), to))(entities);

    public static bool Delete(ILuaEntities entities, object shape)
        => Deletes.GetOrAdd(shape.GetType(), static to => Bind<Func<ILuaEntities, object, bool>>(nameof(DeleteShape), to))(entities, shape);

    /// <summary>A copy of the struct with the table's members in it.</summary>
    public static object With(object value, LuaTable changes)
    {
        var copy = System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value)!;
        foreach (var (name, change) in changes.Members)
        {
            var member = copy.GetType().GetProperty(name) ?? throw new ArgumentException($"{copy.GetType().Name} has no member {name}");
            var type = Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType;
            member.SetValue(copy, change is IConvertible && !type.IsInstanceOfType(change) ? Convert.ChangeType(change, type) : change);
        }

        return copy;
    }

    /// <summary>The entity as another shape, or nil when it is not one.</summary>
    public static object? As(object shape, Type type)
        => Casts.GetOrAdd(type, static to => Bind<Func<object, object?>>(nameof(AsShape), to))(shape);

    public static void Raise(INetworkedEvents events, Type type, LuaTable values)
        => Raises.GetOrAdd(type, static to => Bind<Action<INetworkedEvents, LuaTable>>(nameof(RaiseEvent), to))(events, values);

    public static object Resolve(IDependencyResolver services, Type type)
        => Resolves.GetOrAdd(type, static to => Bind<Func<IDependencyResolver, object>>(nameof(ResolveService), to))(services);

    private static T Bind<T>(string method, Type type) where T : Delegate
        => typeof(LuaGenerics).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type).CreateDelegate<T>();

    private static object? AsShape<T>(object shape) where T : struct, IArchetypeQueryable
        => shape is IArchetypeQueryable entity && entity.Handle.TryAs(out T found) ? found : null;

    private static object ResolveService<T>(IDependencyResolver services) => services.Resolve<T>()!;

    private static void RaiseEvent<T>(INetworkedEvents events, LuaTable values) where T : struct, INetworkedEvent
        => events.Raise((T)With(default(T), values));

    private static List<object> QueryShape<T>(ILuaEntities entities) where T : struct, IArchetypeQueryable => entities.Query<T>();

    private static object CreateShape<T>(ILuaEntities entities) where T : struct, IArchetype => entities.Base.Create<T>();

    private static bool DeleteShape<T>(ILuaEntities entities, object shape) where T : struct, IArchetypeQueryable => entities.Delete((T)shape);
}
