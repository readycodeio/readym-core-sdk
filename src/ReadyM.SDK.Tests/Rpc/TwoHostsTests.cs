using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Serialization;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;
using ReadyM.SDK.Tests.Mods;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// Two hosts in one process that loaded different mods beside the same one: that mod's codes start somewhere else in each,
/// and what one host numbered does not move what the other sends or handles.
/// </summary>
public sealed class TwoHostsTests : IDisposable
{
    private static readonly PlayerId Me = new(1);

    // The mod alone, and the mod behind another one. The second is numbered after the first host's handlers were built
    private readonly Host _alone = new(behindAnother: false);
    private readonly Host _behindAnother = new(behindAnother: true);

    public void Dispose()
    {
        _alone.Dispose();
        _behindAnother.Dispose();
    }

    [Fact]
    public void Each_hosts_rpcs_go_out_and_arrive_on_its_own_codes()
    {
        foreach (var (host, offset) in new[] { (_alone, 0), (_behindAnother, 5), (_alone, 0) })
        {
            host.Client.SendRing(3);
            host.Server.SendRing(Me, 4);

            var toServer = new NetDataReader(host.ToServer.Messages[^1].Writer.CopyData());
            var toClient = new NetDataReader(host.ToClient.Sent[^1].Message);
            var (serverCode, clientCode) = ((RelayMessageCode)toServer.GetVarUShort(), (RelayMessageCode)toClient.GetVarUShort());
            Assert.Equal(ServerRpcManifest.RingCode + (ushort)offset, serverCode);
            Assert.Equal(serverCode, clientCode);

            var body = new NetDataWriter();
            body.Put(toServer.GetRemainingBytes());
            host.ToClient.Deliver(serverCode, Me, body, DimensionId.Main);
            host.ToServer.Deliver(clientCode, ReceivedMessage.Of(toClient.GetRemainingBytes()));
            host.Tick();

            Assert.Equal((4, 3), (host.Client.Rung, host.Server.Rung));
        }
    }

    [Fact]
    public void Each_hosts_events_go_out_on_its_own_codes()
    {
        var first = Raised(_alone);
        var second = Raised(_behindAnother);

        Assert.Equal(TestContracts.Of(TestContracts.ExternalMod).GetOffset(RpcContractKind.NetworkedEvent, NetworkedEventManifest.Id), first);
        Assert.Equal(first + 5, second);
        Assert.Equal(first, Raised(_alone));
    }

    /// <summary>How far a raised event's code is moved, through the events a client's container builds.</summary>
    private static int Raised(Host host)
    {
        host.Events.Raise(new ShoutEvent { ThrowsAt = -1 });

        var sent = new NetDataReader(host.ToServer.Messages[^1].Writer.CopyData());
        return (RelayMessageCode)sent.GetVarUShort() - NetworkedEventManifest.ShoutEventCode;
    }

    /// <summary>A client and a server that loaded the same mods, built by a container as each side's host builds them.</summary>
    private sealed class Host : IDisposable
    {
        private readonly TestContainer _container = new();
        private readonly ArchetypeRegistry _archetypes;
        private readonly SystemRoot _frames;

        public Host(bool behindAnother)
        {
            var store = new EntityStore();
            _archetypes = new ArchetypeRegistry(store, new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);
            _archetypes.SetThread(Thread.CurrentThread);

            _container.Init();
            _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
            _container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
            _container.RegisterSingleton(store);
            _container.RegisterSingleton(_archetypes);
            _container.RegisterSingleton<IArchetypeNames>(_archetypes);
            _container.RegisterSingleton<ReceiveSystem>();
            _container.RegisterSingleton<IRpcClient>(ToServer);
            _container.RegisterSingleton(ToClient.CreateRpcApi());
            _container.RegisterSingleton<IInternedStringIndex>(new StubInternedStrings());
            _container.RegisterSingleton<INetworkedEntityManager>(new FakeNetworkedEntities());
            _container.RegisterSdk();
            _container.RegisterModDeclarations([typeof(ShoutEvent).Assembly], new FailOnErrorLogger());
            GeneratedShapes.RegisterRpcContractsFixMe(_container, typeof(ShoutEvent).Assembly);
            if (behindAnother)
                _container.RegisterSingleton(TestContracts.EarlierMod);
            ClientBell.Registration.Register(_container);
            ServerBell.Registration.Register(_container);

            _frames = new SystemRoot(store);
            _frames.Add(_container.Resolve<ReceiveSystem>());
            Client = _container.Resolve<ClientBell>();
            Server = _container.Resolve<ServerBell>();
            Events = _container.Resolve<IClientNetworkedEvents>();
            Client.OnScopeStart();
            Server.OnScopeStart();
        }

        public FakeRpcClient ToServer { get; } = new();

        public FakeRpcRelay ToClient { get; } = new();

        public ClientBell Client { get; }

        public ServerBell Server { get; }

        public IClientNetworkedEvents Events { get; }

        /// <summary>Runs what arrived.</summary>
        public void Tick() => _frames.Update(default);

        public void Dispose()
        {
            _container.Dispose();
            _archetypes.Dispose();
        }
    }

    private sealed class TestContainer : DependencyContainerBase;
}
