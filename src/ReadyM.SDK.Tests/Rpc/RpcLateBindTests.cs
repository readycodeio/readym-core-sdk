using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// An RPC class as DI hands it out: built from its constructor the way a [Service] is, then late-bound with what its
/// author left out, before anyone receives it.
/// </summary>
public class RpcLateBindTests : ClientSdkTest
{
    public RpcLateBindTests()
    {
        Container.RegisterSingleton<IRpcClient>(new FakeRpcClient());
        Container.RegisterSingleton<IInternedStringIndex>(new StubInternedStrings());
        Container.RegisterSingleton<INetworkedEntityManager>(new FakeNetworkedEntities());
        Container.RegisterSingleton<ReceiveSystem>();
        Container.RegisterSingleton(new Dependency("wired"));
        Container.RegisterSingleton(TestContracts.OfExternalMod());
        RpcBase.Register<Handlers>(Container, ServerRpcManifest.Id);
    }

    [Fact]
    public void A_registered_class_is_one_instance_anything_can_ask_for()
        => Assert.Same(Container.Resolve<Handlers>(), Container.Resolve<Handlers>());

    [Fact]
    public void It_is_handed_what_its_constructor_asked_for()
        => Assert.Equal("wired", Container.Resolve<Handlers>().Saw);

    [Fact]
    public void A_class_from_DI_has_its_late_bound_members()
        => AssertLateBound(Container.Resolve<Handlers>());

    [Fact]
    public void A_class_built_with_new_has_none()
    {
        var handlers = new Handlers(new Dependency("by hand"));

        Assert.Null(handlers.Client);
        Assert.Null(handlers.Entities);
    }

    [Fact]
    public void Registered_twice_it_is_one_instance_late_bound()
    {
        RpcBase.Register<Handlers>(Container, ServerRpcManifest.Id);

        Assert.Same(Container.Resolve<Handlers>(), Container.Resolve<Handlers>());
        AssertLateBound(Container.Resolve<Handlers>());
    }

    /// <summary>A mod that also registers the instance under the API it implements, as the chat mod does.</summary>
    [Fact]
    public void Also_registered_by_hand_under_a_role_it_is_one_instance_late_bound_and_started_once()
    {
        var handlers = Container.Resolve<Handlers>();
        Container.RegisterSingleton<IRole, Handlers>(handlers);

        Assert.Same(handlers, Container.Resolve<IRole>());
        AssertLateBound(handlers);

        ((DependencyContainerBase)Container).StartHostedServices();

        Assert.Equal(1, handlers.Started);
    }

    [Fact]
    public void Built_before_the_codes_are_handed_out_it_throws_naming_its_set()
    {
        Container.RegisterSingleton(new RpcContractRegistry(new FailOnErrorLogger()), replace: true);

        var thrown = Assert.ThrowsAny<Exception>(() => Container.Resolve<Handlers>());

        Assert.Contains($"set {ServerRpcManifest.Id} has no codes yet", thrown.ToString());
    }

    // Late-bound means every member LateBind sets is the container's own singleton
    private void AssertLateBound(Handlers handlers)
    {
        Assert.Same(Container.Resolve<IRpcClient>(), handlers.Client);
        Assert.Same(Container.Resolve<IInternedStringIndex>(), handlers.BoundInternedStrings);
        Assert.Same(Container.Resolve<INetworkedEntityManager>(), handlers.BoundNetworkedEntities);
        Assert.Same(Api, handlers.Entities);
        Assert.Same(Container.Resolve<ILogger>(), handlers.Logger);

        var contracts = Container.Resolve<RpcContractRegistry>();
        Assert.Equal(
            (contracts.GetOffset(RpcContractKind.ServerRpc, ServerRpcManifest.Id), contracts.GetOffset(RpcContractKind.BetweenClientsRpc, ServerRpcManifest.Id)),
            handlers.Offsets);
    }

    private sealed record Dependency(string Value);

    private interface IRole;

    /// <summary>Stands in for an RPC class a mod writes, without the generated half.</summary>
    private sealed class Handlers(Dependency dependency) : RpcBase, IRole
    {
        public string Saw { get; } = dependency.Value;

        public IRpcClient? Client => RelayClient;

        public IInternedStringIndex BoundInternedStrings => SerializationContext.InternedStrings;

        public INetworkedEntityManager? BoundNetworkedEntities => SerializationContext.Entities;

        public (ushort, ushort) Offsets => (ServerRpcOffset, BetweenClientsRpcOffset);

        public int Started { get; private set; }

        protected override void InitRpc() => Started++;

        protected override void DeInitRpc()
        {
        }
    }
}
