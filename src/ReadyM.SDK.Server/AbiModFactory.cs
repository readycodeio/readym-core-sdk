using System.Reflection;
using DryIoc;
using ReadyM.Abi.Server;
using ReadyM.Api.DI;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server;

/// <summary>
/// Builds the entry of an SDK 2.0 mod from a dependency container of its own, as a 1.0 mod has one: every contract's
/// proxy is in it with nothing written for it, then what the SDK offers over the host ABI, then what the mod registers
/// in an optional <c>static void Register(IDependencyRegistrar)</c> on its entry; the entry is resolved from it.
/// Before that, the shapes the mod was built against are bound to where this server holds them: each field by its name,
/// so a shape that has only gained fields since the mod was built still fits, and one that lost or changed a field
/// refuses the mod, saying which.
/// </summary>
public sealed class AbiModFactory : IAbiModFactory
{
    private sealed class ModContainer : DependencyContainerBase
    {
        public void Add(Type service, object instance) => Container.RegisterInstance(service, instance);
        public void Add(Type implementation) => Container.Register(implementation);
        public object Build(Type service) => Container.Resolve(service);
    }

    public IAbiMod Create(Type entry, IReadOnlyDictionary<Type, object> proxies)
    {
        BindShapes(entry, proxies);

        var services = new ModContainer();
        services.Init();

        foreach (var (contract, proxy) in proxies)
            services.Add(contract, proxy);

        services.RegisterSingleton<IEntities, AbiEntities>();

        var register = entry.GetMethod("Register", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, [typeof(IDependencyRegistrar)]);
        register?.Invoke(null, [services]);

        services.Add(entry);
        var mod = (IAbiMod)services.Build(entry);
        RegisterHandlers(entry, mod, services);
        return mod;
    }

    // The generator writes SdkShapes.Handlers into a mod with [CreateHandler] or [DeleteHandler] methods: each is called
    // on its class from the mod's container, with the entity as the shape the method takes
    private static void RegisterHandlers(Type entry, IAbiMod mod, ModContainer services)
    {
        var handlers = entry.Assembly.GetTypes().FirstOrDefault(t => t is { Name: "SdkShapes", IsAbstract: true, IsSealed: true })
            ?.GetMethod("Handlers", BindingFlags.Static | BindingFlags.Public, [typeof(Func<Type, object>), typeof(Func<string, bool, Action<long>, int>)]);
        if (handlers is null)
            return;

        // The entities are what a handler's entity is read through
        services.Build(typeof(IEntities));
        var api = AbiEntityApi.Current ?? throw new InvalidOperationException("The mod's entities were not built.");
        try
        {
            // The entry's own handlers are the entry's: the one instance that is the mod
            handlers.Invoke(null, [(Func<Type, object>)(type => type == entry ? mod : services.Build(type)), (Func<string, bool, Action<long>, int>)api.On]);
        }
        catch (TargetInvocationException e) when (e.InnerException is { } refused)
        {
            throw new InvalidOperationException($"{entry.Assembly.GetName().Name}: a handler could not be registered: {refused.Message}", refused);
        }
    }

    // The generator writes SdkShapes.Bind into a mod that uses declared shapes: it asks for each shape's size and each
    // field's offset, giving the type the field had when the mod was built
    private static void BindShapes(Type entry, IReadOnlyDictionary<Type, object> proxies)
    {
        var shapes = entry.Assembly.GetTypes().FirstOrDefault(t => t is { Name: "SdkShapes", IsAbstract: true, IsSealed: true });
        if (shapes is null)
            return;

        var mod = entry.Assembly.GetName().Name;
        var bind = shapes.GetMethod("Bind", BindingFlags.Static | BindingFlags.Public,
                [typeof(Func<string, int>), typeof(Func<string, string, long, int>), typeof(Func<string, string, long>), typeof(Func<string, string, int>)])
            ?? throw new InvalidOperationException($"{mod} was built against another version of the SDK than this server runs: rebuild {mod}.");
        if (!proxies.TryGetValue(typeof(IEcs), out var proxy) || proxy is not IEcs ecs)
            throw new InvalidOperationException($"{mod} uses declared shapes, which this server's host ABI does not export.");

        // A component is a mixin, or a shape's own fields under the shape's name
        int Size(string shape)
        {
            var size = ecs.ShapeSize(shape);
            return size >= 0 ? size : throw new InvalidOperationException(
                $"{mod} uses {shape}, which no mod on this server declares: install the mod that declares it, or rebuild {mod} against its current declarations.");
        }

        int Field(string shape, string field, long type)
        {
            var offset = ecs.FieldOffset(shape, field);
            if (offset < 0)
                throw new InvalidOperationException($"{mod} uses the field {field} of {shape}, which the shape no longer has: rebuild {mod} against its current declaration.");

            return ecs.FieldType(shape, field) == type ? offset : throw new InvalidOperationException(
                $"{mod} was built against another type of the field {field} of {shape} than this server holds: rebuild {mod} against its current declaration.");
        }

        try
        {
            // A field's write recipe, where it has one: 0 leaves the field read only
            bind.Invoke(null, [(Func<string, int>)Size, (Func<string, string, long, int>)Field, (Func<string, string, long>)ecs.WriteRecipe, (Func<string, string, int>)ecs.StringForm]);
        }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException refused)
        {
            throw refused;
        }
    }
}
