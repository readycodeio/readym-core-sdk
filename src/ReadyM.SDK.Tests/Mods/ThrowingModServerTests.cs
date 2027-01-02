using System.Diagnostics;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Tests.ExternalMod;
using ReadyM.SDK.Tests.Generated;

namespace ReadyM.SDK.Tests.Mods;

/// <summary>A mod's method that throws on the server costs that one call, and the log says which method it was.</summary>
public sealed class ThrowingModServerTests : IDisposable
{
    private static readonly PlayerId Somebody = new(5);

    private readonly ErrorRecordingLogger _log = new();
    private readonly FakeRelay _world = new();
    private readonly FakeRpcRelay _rpc = new();

    public ThrowingModServerTests() => _world.RegisterShapes(typeof(FakeRelay).Assembly);

    public void Dispose() => _world.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_update_that_throws_costs_its_own_service_this_tick(bool watched)
    {
        using var board = new ModTimingsBoard(new FailOnErrorLogger<ModTimingsBoard>());
        var now = 500 * Stopwatch.Frequency;

        if (watched)
            board.Read(new byte[4096], now);

        var counting = new Counting();
        new WatchedServiceUpdates(board, _log).Update([new Faulty { Armed = true }, counting], new UpdateTime(0.5f, 1f), now);

        Assert.Equal(1, counting.Ticks);
        AssertOnly("Faulty.Update", "Update");
    }

    [Theory]
    [InlineData(Stage.Validate, "Check")]
    [InlineData(Stage.Filter, "Soften")]
    public void A_deciding_handler_that_throws_refuses_the_event(Stage stage, string method)
    {
        var listener = Raise((int)stage);

        Assert.DoesNotContain(Stage.Apply, listener.Ran);
        Assert.Equal(Somebody, Assert.Single(_rpc.Sent).Player);
        AssertOnly($"ShoutBreaker.{method}", method);
        Assert.Contains($"at Stage.{stage} of ShoutEvent", _log.Errors[0]);
        Assert.Contains("the event is refused", _log.Errors[0]);
    }

    [Theory]
    [InlineData(Stage.Apply, "Shake")]
    [InlineData(Stage.Observe, "Note")]
    public void Any_other_handler_that_throws_is_skipped(Stage stage, string method)
    {
        var listener = Raise((int)stage);

        Assert.Equal([Stage.Validate, Stage.Apply, Stage.Observe], listener.Ran);
        Assert.Empty(_rpc.Sent);
        AssertOnly($"ShoutBreaker.{method}", method);
    }

    [Fact]
    public void An_apply_that_skips_the_raising_client_and_throws_is_skipped()
    {
        var listener = Raise(ShoutBreaker.InSkippingApply);

        Assert.Equal([Stage.Validate, Stage.Apply, Stage.Observe], listener.Ran);
        AssertOnly("ShoutBreaker.Echo", "Echo");
    }

    /// <summary>The handler throws when it runs, so an error says that it did.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_apply_that_skips_the_raising_client_runs_everywhere_else(bool raisedHere)
    {
        var shout = new ShoutEvent { ThrowsAt = ShoutBreaker.InSkippingApply };

        new ShoutEventHandlers(new ShoutBreaker(), new ShoutListener(), _log)
            .Run(Stage.Apply, ref shout, new EventContext(Somebody, raisedHere, new EventCancellation(), DimensionId.Main));

        Assert.Equal(raisedHere ? 0 : 1, _log.Errors.Count);
    }

    [Fact]
    public void A_rejected_handler_that_throws_leaves_the_others_told_of_the_refusal()
    {
        var listener = Raise((int)Stage.Rejected);

        Assert.Equal([Stage.Validate, Stage.Rejected], listener.Ran);
        Assert.Single(_rpc.Sent);
        AssertOnly("ShoutBreaker.Sulk", "Sulk");
    }

    [Fact]
    public void An_rpc_handler_that_throws_costs_that_message()
    {
        using var rpc = _rpc.CreateRpcApi();
        var bell = new ServerBell();
        bell.LateBind(rpc, new StubInternedStrings(), new FakeNetworkedEntities(), _world.CreateEntityApi(), _log);
        bell.OnScopeStart();
        var ring = ServerRpcManifest.RingCode + ServerRpcManifest.Offset;

        foreach (var times in new[] { 0, 3 })
        {
            var message = new NetDataWriter();
            message.Put(times);
            _rpc.Deliver(ring, Somebody, message, DimensionId.Main);
        }

        Assert.Equal(3, bell.Rung);
        AssertOnly("ServerBell.OnRing", "OnRing");
        Assert.Contains($"for Ring from player {Somebody}", _log.Errors[0]);
        bell.Dispose();
    }

    /// <summary>Raises a shout one handler throws on at <paramref name="throwsAt"/>, beside handlers that do not.</summary>
    private ShoutListener Raise(int throwsAt)
    {
        var api = _world.CreateEntityApi();
        using var rpc = _rpc.CreateRpcApi();
        var scopes = new ServerEventScopes(api);
        scopes.PlayerConnected(Somebody);
        var listener = new ShoutListener();

        var logger = new FailOnErrorLogger();
        var queue = new GameEventQueue(logger, RpcSide.Server);
        var registry = new GameEventRegistry(queue, [new NetworkedGameEventRegistration<ShoutEvent>(
            new ShoutEventContract(), new StubInternedStrings(), new FakeNetworkedEntities(), logger)]);
        using var transport = new ServerGameEventTransport(registry, rpc, new NetworkedEventEntityReader(api, logger),
            new ServerNetworkedEventPolicy(scopes), scopes, new ServerNetworkedEventSender(rpc, new ServerEntities(api), new FakePlayers()));
        var handlers = new ShoutEventHandlers(new ShoutBreaker(), listener, _log);
        var events = new GameEventCoordinator(queue, [new GameEventHandlerSet<ShoutEvent>([handlers])], [transport]);
        new ServerGameEvents(registry, api, scopes).RaiseAs(Somebody, new ShoutEvent { ThrowsAt = throwsAt });
        events.Drain();

        return listener;
    }

    private void AssertOnly(string handler, string method)
    {
        Assert.Contains($"{handler} of mod 'ReadyM.SDK.Tests' threw", Assert.Single(_log.Errors));
        var thrown = Assert.IsType<ModBugException>(Assert.Single(_log.Exceptions));
        Assert.Contains($"{method}(", thrown.StackTrace);
    }
}
