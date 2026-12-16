using DryIoc;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// A server RPC class as DI hands it out: built from its constructor, then late-bound with what its author left out,
/// before anyone receives it.
/// </summary>
public sealed class ServerRpcLateBindTests : IDisposable
{
    private readonly Container _container = new();

    private int _lateBinds;

    public ServerRpcLateBindTests()
    {
        _container.Init();
        _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));

        // LateBind asks for the logger once each time it runs, and nothing else here asks for it, so each resolve of it
        // counts one LateBind
        _container.Container.RegisterDelegate<ILogger>(_ =>
        {
            _lateBinds++;
            return new FailOnErrorLogger();
        }, Reuse.Transient);

        // The container owns the relay and the APIs, so disposing the container disposes them
        var relay = new FakeRelay();
        _container.RegisterSingleton(relay);
        relay.RegisterShapes(typeof(FakeRelay).Assembly);
        _container.RegisterSingleton<IEntityApi>(relay.CreateEntityApi());
        _container.RegisterSingleton(new FakeRpcRelay().CreateRpcApi());
        _container.RegisterSingleton<IRelaySerializerRegistration, DefaultRelaySerializerRegistration>();
        _container.RegisterSingleton<IRelaySerializer, RelaySerializer>();

        ServerRpcHandlersBase.Register<Handlers>(_container);
    }

    public void Dispose() => _container.Dispose();

    [Fact]
    public void A_class_from_DI_has_its_late_bound_members()
    {
        var handlers = _container.Resolve<Handlers>();

        Assert.Same(_container.Resolve<RpcApi>(), handlers.BoundRpc);
        Assert.Same(_container.Resolve<IEntityApi>(), handlers.Entities);
        Assert.NotNull(handlers.Logger);
    }

    [Fact]
    public void Registered_twice_it_is_one_instance_late_bound_once()
    {
        ServerRpcHandlersBase.Register<Handlers>(_container);

        Assert.Same(_container.Resolve<Handlers>(), _container.Resolve<Handlers>());
        Assert.Equal(1, _lateBinds);
    }

    /// <summary>A mod that maps the API it implements onto the class, as the chat mod does.</summary>
    [Fact]
    public void Resolved_through_a_mapped_role_it_has_its_late_bound_members()
    {
        _container.RegisterMapping<IRole, Handlers>();

        var handlers = (Handlers)_container.Resolve<IRole>();

        Assert.Same(_container.Resolve<RpcApi>(), handlers.BoundRpc);
    }

    [Fact]
    public void Resolved_through_a_mapped_role_and_as_the_class_it_is_one_instance_late_bound_once()
    {
        _container.RegisterMapping<IRole, Handlers>();

        Assert.Same(_container.Resolve<IRole>(), _container.Resolve<Handlers>());
        Assert.Same(_container.Resolve<Handlers>(), Assert.Single(_container.ResolveAll<IRole>()));
        Assert.Equal(1, _lateBinds);
    }

    /// <summary>A mod that also registers the instance under the API it implements by hand.</summary>
    [Fact]
    public void Also_registered_by_hand_under_a_role_it_is_one_instance_late_bound_and_started_once()
    {
        var handlers = _container.Resolve<Handlers>();
        _container.RegisterSingleton<IRole, Handlers>(handlers);

        Assert.Same(handlers, _container.Resolve<IRole>());
        Assert.Equal(1, _lateBinds);

        _container.StartHostedServices();

        Assert.Equal(1, handlers.Started);
    }

    private sealed class Container : DependencyContainerBase;

    private interface IRole;

    /// <summary>Stands in for an RPC class a mod writes, without the generated half.</summary>
    private sealed class Handlers : ServerRpcHandlersBase, IRole
    {
        public RpcApi BoundRpc => Rpc;

        public int Started { get; private set; }

        protected override void InitRpc() => Started++;

        protected override void DeInitRpc()
        {
        }
    }
}
