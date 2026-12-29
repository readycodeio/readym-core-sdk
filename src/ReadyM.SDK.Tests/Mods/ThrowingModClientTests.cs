using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using LiteNetLib.Utils;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Mods;

/// <summary>A mod's method that throws on the client costs that one call, and the log says which method it was.</summary>
public class ThrowingModClientTests : ClientSdkTest
{
    private readonly ErrorRecordingLogger _log;

    private Settlement _town;

    public ThrowingModClientTests() : this(new ErrorRecordingLogger())
    {
    }

    private ThrowingModClientTests(ErrorRecordingLogger log) : base(log) => _log = log;

    [Fact]
    public void An_update_that_throws_costs_its_own_service_this_frame()
    {
        Container.Resolve<Faulty>().Armed = true;

        Frame();
        Frame();

        Assert.Equal(2, Container.Resolve<Counting>().Ticks);
        Assert.Equal(2, _log.Errors.Count);
        AssertNames(0, "Faulty.Update", "Update");
    }

    [Fact]
    public void A_timed_update_that_throws_costs_its_own_service_this_frame()
    {
        var faulty = Container.Resolve<Faulty>();
        faulty.Armed = true;
        var counting = Container.Resolve<Counting>();

        new ServiceTimings(_log) { Wanted = true }.UpdateTimed([faulty, counting], new UpdateTime(0.5f, 1f));

        Assert.Equal(1, counting.Ticks);
        AssertOnly("Faulty.Update", "Update");
    }

    [Fact]
    public void A_start_that_throws_leaves_the_other_services_started()
    {
        Container.Resolve<Faulty>().Armed = true;

        new ServiceStarter(Container.ResolveAll<IService>(), _log).OnScopeStart();

        Assert.Equal(1, Container.Resolve<Bookends>().Started);
        Assert.Equal(1, Container.Resolve<Lanterns>().Enables);
        Assert.True(Container.Resolve<StartOnly>().Started);
        AssertOnly("Faulty.Start, or its first OnEnabled,", "Start");
    }

    [Fact]
    public void A_switch_that_throws_still_moves_and_the_next_one_too()
    {
        var services = Container.Resolve<IServices>();
        var faulty = Container.Resolve<Faulty>();
        faulty.Armed = true;

        services.Disable<Faulty>();
        services.Disable<Lanterns>();
        Frame();

        Assert.False(faulty.Enabled);
        Assert.Equal(1, Container.Resolve<Lanterns>().Disables);
        Assert.Equal(1, Container.Resolve<Counting>().Ticks);
        AssertOnly("Faulty.OnDisabled", "OnDisabled");

        services.Enable<Faulty>();
        services.Enable<Lanterns>();
        Frame();

        Assert.True(faulty.Enabled);
        Assert.Equal(1, Container.Resolve<Lanterns>().Enables);
        AssertNames(1, "Faulty.OnEnabled", "OnEnabled");
    }

    [Fact]
    public void Create_handlers_that_throw_leave_the_entity_its_handle_and_the_other_handlers()
    {
        var brittle = Entities.Create<Brittle>();

        Assert.True(EntityHandle.Of(brittle).IsAlive());
        Assert.Equal(1, Container.Resolve<BrittleCounter>().Came);
        Assert.Equal(2, _log.Errors.Count);
        AssertNames(0, "Brittle.OnCreatedRegistration", "OnCreated");
        AssertNames(1, "BrittleBreaker.CameWatch", "Came");
        Assert.Contains($"entity {EntityHandle.Of(brittle).Id}", _log.Errors[0]);
    }

    /// <summary>What releases native memory listens to the same delete, after the mods' handlers.</summary>
    [Fact]
    public void Delete_handlers_that_throw_stop_neither_the_other_handlers_nor_what_runs_after_them()
    {
        var brittle = Entities.Create<Brittle>();
        _log.Errors.Clear();
        _log.Exceptions.Clear();
        var released = 0;
        Store.OnEntityDelete += _ => released++;

        Entities.Delete(brittle);

        Assert.Equal(1, released);
        Assert.False(EntityHandle.Of(brittle).IsAlive());
        Assert.Equal(1, Container.Resolve<BrittleCounter>().Went);
        Assert.Equal(2, _log.Errors.Count);
        AssertNames(0, "BrittleBreaker.WentDeleteWatch", "Went");
        AssertNames(1, "Brittle.OnDeletedDeleteRegistration", "OnDeleted");
    }

    [Fact]
    public void A_rollback_that_throws_leaves_the_other_raises_rolled_back()
    {
        const RelayMessageCode code = RelayMessageCode.MinAnyCustomEvent;
        var undone = 0;
        PredictedRaises.StartRaise(code, 0).Predicting(() => { }).Rollback(BrokenRollback);
        PredictedRaises.StartRaise(code, 0).Predicting(() => { }).Rollback(() => undone++);

        PredictedRaises.RollBackRefused(code);

        Assert.Equal(1, undone);
        Assert.Equal(0, PredictedRaises.PendingCount);
        AssertOnly($"{nameof(ThrowingModClientTests)}.{nameof(BrokenRollback)}", nameof(BrokenRollback));
    }

    /// <summary>The raise is still held, so what it guessed before the throw goes back with it.</summary>
    [Fact]
    public void A_prediction_that_throws_is_still_rolled_back()
    {
        const RelayMessageCode code = RelayMessageCode.MinAnyCustomEvent;
        var undone = 0;
        _town = Entities.Create<Settlement>();

        PredictedRaises.StartRaise(code, 0).Predicting(BrokenPrediction).Rollback(() => undone++);

        AssertOnly($"{nameof(ThrowingModClientTests)}.{nameof(BrokenPrediction)}", nameof(BrokenPrediction));
        Assert.Equal(1, PredictedRaises.PendingCount);
        Assert.True(_town.LockdownActive);

        PredictedRaises.RollBackRefused(code);

        Assert.False(_town.LockdownActive);
        Assert.Equal(1, undone);
    }

    [Fact]
    public void A_mapping_registration_that_throws_leaves_the_next_one_registered()
    {
        var healthy = new Mappings();

        _ = new ShapeMappingRegistry([new BrokenMappings(), healthy], _log);

        Assert.True(healthy.Registered);
        AssertOnly($"{nameof(BrokenMappings)}.Register", "Register");
    }

    [Fact]
    public void An_rpc_handler_that_throws_costs_that_message()
    {
        var relay = new FakeRpcClient();
        Container.RegisterSingleton<IRpcClient>(relay);
        Container.RegisterSingleton<IRelaySerializerRegistration, DefaultRelaySerializerRegistration>();
        Container.RegisterSingleton<IRelaySerializer, RelaySerializer>();
        Container.RegisterSingleton<IInternedStringIndex>(new StubInternedStrings());
        Container.RegisterSingleton<INetworkedEntityManager>(new FakeNetworkedEntities());
        Container.RegisterSingleton<ReceiveSystem>();
        RpcBase.Register<ClientBell>(Container);
        var frames = new SystemRoot(Store);
        frames.Add(Container.Resolve<ReceiveSystem>());
        var bell = Container.Resolve<ClientBell>();
        bell.OnScopeStart();
        const RelayMessageCode ring = ServerRpcManifest.RingCode;

        relay.Deliver(ring + ServerRpcManifest.Offset, Times(0));
        relay.Deliver(ring + ServerRpcManifest.Offset, Times(3));
        frames.Update(default);

        Assert.Equal(3, bell.Rung);
        AssertOnly("ClientBell.OnRing", "OnRing");
        Assert.Contains("for Ring from the server", _log.Errors[0]);
    }

    private static NetDataWriter Times(int times)
    {
        var message = new NetDataWriter();
        message.Put(times);
        return message;
    }

    private static void BrokenRollback() => throw new ModBugException(nameof(BrokenRollback));

    private void BrokenPrediction()
    {
        _town.PredictLockdownActive(true);
        throw new ModBugException(nameof(BrokenPrediction));
    }

    private void AssertOnly(string handler, string method)
    {
        Assert.Single(_log.Errors);
        AssertNames(0, handler, method);
    }

    private void AssertNames(int entry, string handler, string method)
    {
        Assert.Contains($"{handler} of mod 'ReadyM.SDK.Tests' threw", _log.Errors[entry]);
        Assert.IsType<ModBugException>(_log.Exceptions[entry]);
        Assert.Contains($"{method}(", _log.Exceptions[entry]!.StackTrace);
    }

    private sealed class BrokenMappings : IShapeMappingRegistration
    {
        public void Register(IShapeMappingRegistry registry) => throw new ModBugException(nameof(Register));
    }

    private sealed class Mappings : IShapeMappingRegistration
    {
        public bool Registered { get; private set; }

        public void Register(IShapeMappingRegistry registry) => Registered = true;
    }
}
