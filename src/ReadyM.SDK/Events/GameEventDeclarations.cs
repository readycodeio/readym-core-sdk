using System.Reflection;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.RPC;

namespace ReadyM.SDK.Events;

/// <summary>The game events and handlers the loaded assemblies declare.</summary>
internal sealed class NetworkedEventRegistry(ILogger logger) : INetworkedEventRegistry
{
    /// <summary>The generated classes, and their static methods, that declare an assembly's events and handlers.</summary>
    private static readonly (string Type, string Method)[] GeneratedDeclarations =
    [
        ("ReadyM.SDK.Generated.NetworkedEventDeclarations", "DeclareAll"),
        ("ReadyM.SDK.Generated.NetworkedEventHandlerDeclarations", "DeclareAll"),
    ];

    private readonly Dictionary<Type, Declaration> _contracts = [];
    private readonly Dictionary<Type, HandlerDeclaration> _handlers = [];

    public void DeclareLocal<T>() where T : struct, IGameEvent
        => _contracts[typeof(T)] = new LocalDeclaration<T>();

    public void Declare<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent
        => _contracts[typeof(T)] = new NetworkedDeclaration<T>(contract);

    public void AddHandlers<THandlers, T>(RpcSide side)
        where THandlers : class, IGameEventHandlers<T>
        where T : struct, IGameEvent
        => _handlers[typeof(THandlers)] = new HandlerDeclaration<THandlers, T>(side);

    /// <summary>Runs the generated declarations of every assembly that has any. Declaring twice is harmless.</summary>
    public void DeclareGenerated(IEnumerable<Assembly> assemblies)
    {
        foreach (var assembly in assemblies.Distinct())
        {
            try
            {
                if (DeclareGenerated(assembly))
                    logger.LogDebug("Declared game events from {Assembly}", assembly.GetName().Name);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to declare game events from {Assembly}", assembly.GetName().Name);
            }
        }
    }

    public void RegisterAll<TTransport>(IDependencyContainer container, RpcSide side)
        where TTransport : class, IGameEventTransport
    {
        var handlers = _handlers.Values.Where(entry => entry.Side == side).ToList();
        foreach (var entry in handlers)
            entry.Register(container);

        // A mod's Common assembly can be loaded in several contexts.
        var replicated = false;
        foreach (var copies in _contracts.Values.GroupBy(entry => Identity(entry.Event)))
        {
            var declaration = CopyHandledHere(copies, handlers);
            declaration.Register(container);
            replicated |= declaration.Replicated;
        }

        if (replicated)
            container.RegisterSingleton<IGameEventTransport, TTransport>();
    }

    private bool DeclareGenerated(Assembly assembly)
    {
        var declared = false;

        foreach (var (type, method) in GeneratedDeclarations)
        {
            if (assembly.GetType(type, throwOnError: false)?.GetMethod(method, BindingFlags.Public | BindingFlags.Static)
                is not { } declare)
                continue;

            declare.Invoke(null, [this]);
            declared = true;
        }

        return declared;
    }

    /// <summary>
    /// The copy of an event whose type this side's handlers name, so the registry and its handlers agree on
    /// the type. Any copy will do for an event no handler here names.
    /// </summary>
    private static Declaration CopyHandledHere(IEnumerable<Declaration> copies, List<HandlerDeclaration> handlers)
    {
        var all = copies.ToList();

        foreach (var copy in all)
            if (handlers.Any(entry => entry.Event == copy.Event))
                return copy;

        return all[0];
    }

    /// <summary>The same for every copy of one event: its name, and the name of the assembly that declared it.</summary>
    private static string Identity(Type declared) => declared.FullName + ", " + declared.Assembly.GetName().Name;

    private abstract class Declaration(Type type, bool replicated)
    {
        public Type Event => type;
        public bool Replicated => replicated;
        public abstract void Register(IDependencyContainer container);
    }

    private sealed class LocalDeclaration<T>() : Declaration(typeof(T), false) where T : struct, IGameEvent
    {
        public override void Register(IDependencyContainer container)
        {
            container.RegisterSingleton<IGameEventRegistration, LocalGameEventRegistration<T>>();
            container.RegisterSingleton<IGameEventHandlerSet, GameEventHandlerSet<T>>();
        }
    }

    private sealed class NetworkedDeclaration<T>(INetworkedEventContract<T> contract) : Declaration(typeof(T), true)
        where T : struct, INetworkedEvent
    {
        public override void Register(IDependencyContainer container)
        {
            container.RegisterSingleton(contract);
            container.RegisterSingleton<IGameEventRegistration, NetworkedGameEventRegistration<T>>();
            container.RegisterSingleton<IGameEventHandlerSet, GameEventHandlerSet<T>>();
        }
    }

    private abstract class HandlerDeclaration(Type type, RpcSide side)
    {
        public Type Event => type;
        public RpcSide Side => side;
        public abstract void Register(IDependencyContainer container);
    }

    private sealed class HandlerDeclaration<THandlers, T>(RpcSide side) : HandlerDeclaration(typeof(T), side)
        where THandlers : class, IGameEventHandlers<T>
        where T : struct, IGameEvent
    {
        public override void Register(IDependencyContainer container)
            => container.RegisterSingleton<IGameEventHandlers<T>, THandlers>();
    }
}
