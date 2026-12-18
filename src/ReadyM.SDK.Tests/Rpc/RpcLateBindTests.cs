using DryIoc;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// An RPC class as DI hands it out: built from its constructor the way a [Service] is, then late-bound with what its
/// author left out, before anyone receives it.
/// </summary>
public class RpcLateBindTests : ClientSdkTest
{
    private int _lateBinds;

    public RpcLateBindTests()
    {
        // LateBind asks for the relay client once each time it runs, and nothing else here asks for it after the
        // receive system is built, so each resolve of it counts one LateBind
        var client = new FakeRpcClient();
        ((DependencyContainerBase)Container).Container.RegisterDelegate<IRpcClient>(_ =>
        {
            _lateBinds++;
            return client;
        }, Reuse.Transient);

        Container.RegisterSingleton<IRelaySerializerRegistration, DefaultRelaySerializerRegistration>();
        Container.RegisterSingleton<IRelaySerializer, RelaySerializer>();
        Container.RegisterSingleton<ReceiveSystem>();
        Container.RegisterSingleton(new Dependency("wired"));
        RpcBase.Register<Handlers>(Container);

        _ = Container.Resolve<ReceiveSystem>();
        _lateBinds = 0;
    }

    [Fact]
    public void A_registered_class_is_one_instance_anything_can_ask_for()
        => Assert.Same(Container.Resolve<Handlers>(), Container.Resolve<Handlers>());

    [Fact]
    public void It_is_handed_what_its_constructor_asked_for()
        => Assert.Equal("wired", Container.Resolve<Handlers>().Saw);

    [Fact]
    public void A_class_from_DI_has_its_late_bound_members()
    {
        var handlers = Container.Resolve<Handlers>();

        Assert.Same(Container.Resolve<IRpcClient>(), handlers.Client);
        Assert.Same(Api, handlers.Entities);
        Assert.NotNull(handlers.Logger);
    }

    [Fact]
    public void A_class_built_with_new_has_none()
    {
        var handlers = new Handlers(new Dependency("by hand"));

        Assert.Null(handlers.Client);
        Assert.Null(handlers.Entities);
    }

    [Fact]
    public void Registered_twice_it_is_one_instance_late_bound_once()
    {
        RpcBase.Register<Handlers>(Container);

        Assert.Same(Container.Resolve<Handlers>(), Container.Resolve<Handlers>());
        Assert.Equal(1, _lateBinds);
    }

    /// <summary>A mod that also registers the instance under the API it implements, as the chat mod does.</summary>
    [Fact]
    public void Also_registered_by_hand_under_a_role_it_is_one_instance_late_bound_and_started_once()
    {
        var handlers = Container.Resolve<Handlers>();
        Container.RegisterSingleton<IRole, Handlers>(handlers);

        Assert.Same(handlers, Container.Resolve<IRole>());
        Assert.Equal(1, _lateBinds);

        ((DependencyContainerBase)Container).StartHostedServices();

        Assert.Equal(1, handlers.Started);
    }

    private sealed record Dependency(string Value);

    private interface IRole;

    /// <summary>Stands in for an RPC class a mod writes, without the generated half.</summary>
    private sealed class Handlers(Dependency dependency) : RpcBase, IRole
    {
        public string Saw { get; } = dependency.Value;

        public IRpcClient? Client => RelayClient;

        public int Started { get; private set; }

        protected override void InitRpc() => Started++;

        protected override void DeInitRpc()
        {
        }
    }
}
