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
        var services = new ModContainer();
        services.Init();

        foreach (var (contract, proxy) in proxies)
            services.Add(contract, proxy);

        services.RegisterSingleton<IEntities, AbiEntities>();

        var register = entry.GetMethod("Register", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, [typeof(IDependencyRegistrar)]);
        register?.Invoke(null, [services]);

        services.Add(entry);
        return (IAbiMod)services.Build(entry);
    }
}
