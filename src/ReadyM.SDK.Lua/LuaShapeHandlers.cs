using System.Reflection;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Lua;

internal sealed class LuaShapeHandlers
{
    private Action<EntityHandle>? _created;
    private Action<EntityHandle>? _deleted;

    internal static void Register(IDependencyRegistrar services, LuaShape shape, LuaMod mod)
    {
        var created = shape.GetMemberValue("OnCreated", rawGet: true);
        var deleted = shape.GetMemberValue("OnDeleted", rawGet: true);
        if (created is null && deleted is null)
            return;

        var register = typeof(LuaShapeHandlers).GetMethod(nameof(RegisterShape), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(shape.Type!).CreateDelegate<Action<IDependencyRegistrar, LuaMod, object?, object?>>();
        register(services, mod, created, deleted);
    }

    private static void RegisterShape<T>(IDependencyRegistrar services, LuaMod mod, object? created, object? deleted)
        where T : struct, IArchetypeQueryable
    {
        var handlers = new LuaShapeHandlers { _created = Bind(created), _deleted = Bind(deleted) };
        mod.Track(() => handlers._created = handlers._deleted = null);
        if (handlers._created is not null)
            services.RegisterSingleton<CreateHandlerRegistration>(new Created<T>(handlers));
        if (handlers._deleted is not null)
            services.RegisterSingleton<DeleteHandlerRegistration>(new Deleted<T>(handlers));

        Action<EntityHandle>? Bind(object? function)
        {
            if (function is null)
                return null;
            LuaMod.CheckFunction(function);
            return handle => mod.InvokeHandler(function, LuaArgument.ByValue(new T { Handle = handle }).Value);
        }
    }

    private sealed class Created<T>(LuaShapeHandlers handlers)
        : CreateHandlerRegistration(default(T).Components, declaredByShape: true) where T : struct, IArchetypeQueryable
    {
        protected internal override void Run(in EntityHandle handle) => handlers._created?.Invoke(handle);
    }

    private sealed class Deleted<T>(LuaShapeHandlers handlers)
        : DeleteHandlerRegistration(default(T).Components, declaredByShape: true) where T : struct, IArchetypeQueryable
    {
        protected internal override void Run(in EntityHandle handle) => handlers._deleted?.Invoke(handle);
    }
}
