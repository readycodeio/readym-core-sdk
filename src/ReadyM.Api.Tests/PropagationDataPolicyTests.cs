using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Helpers;
using ReadyM.Api.Mapping;
using ReadyM.Api.Mapping.Policies.Data;
using ReadyM.Api.Mapping.Policies.Data.Common;
using ReadyM.Api.Mapping.Tags;

namespace ReadyM.Api.Tests;

/// <summary>
/// The three policies a component carries when it says which way its values travel and nothing
/// about who owns it. Pull is game to ECS, push is ECS to game, override is a write from the API.
/// </summary>
public class PropagationDataPolicyTests
{
    private struct BothWays : IAlwaysPropagates;

    private struct GameOwned : IAlwaysPropagatesToEcsOnly;

    private struct EcsOwned : IAlwaysPropagatesToGameOnly;

    private struct ServerOwned : IServerAuthoritative;

    private readonly DataSideChannel _channel = new(new NativeComponentRegistry([]));
    private readonly MappingPolicyDirectory _directory;

    public PropagationDataPolicyTests()
    {
        _directory = new MappingPolicyDirectory(_channel, [new PropagationDataPolicyFactory(_channel)], []);
    }

    [Fact]
    public void Both_ways_allows_everything()
    {
        var policy = _directory.ForData(typeof(BothWays));

        Assert.True(policy.ShouldGameCopyToEcs(default));
        Assert.True(policy.ShouldEcsCopyToGame(default));
        Assert.True(policy.CanSetFromApi(default));
        Assert.True(policy.CanGameSetLocally(default));
    }

    [Fact]
    public void A_game_owned_value_is_pulled_and_never_written()
    {
        var policy = _directory.ForData(typeof(GameOwned));

        Assert.True(policy.ShouldGameCopyToEcs(default));
        Assert.False(policy.ShouldEcsCopyToGame(default));
        Assert.False(policy.CanSetFromApi(default));
        Assert.True(policy.CanGameSetLocally(default));
    }

    [Fact]
    public void An_ecs_owned_value_is_pushed_and_never_read_back()
    {
        var policy = _directory.ForData(typeof(EcsOwned));

        Assert.False(policy.ShouldGameCopyToEcs(default));
        Assert.True(policy.ShouldEcsCopyToGame(default));
        Assert.True(policy.CanSetFromApi(default));
        Assert.False(policy.CanGameSetLocally(default));
    }

    /// <summary>The server's word is applied to the game and nothing on this side writes it back.</summary>
    [Fact]
    public void A_server_owned_value_is_pushed_and_never_written_here()
    {
        var policy = _directory.ForData(typeof(ServerOwned));

        Assert.False(policy.ShouldGameCopyToEcs(default));
        Assert.True(policy.ShouldEcsCopyToGame(default));
        Assert.False(policy.CanSetFromApi(default));
        Assert.False(policy.CanGameSetLocally(default));
    }

    /// <summary>Applying a value to the game must not read it straight back out, and the reverse.</summary>
    [Fact]
    public void A_propagation_in_flight_does_not_bounce()
    {
        var policy = _directory.ForData(typeof(BothWays));

        using (_channel.PushScope<PropagatingToGameScope<BothWays>>())
            Assert.False(policy.ShouldGameCopyToEcs(default));

        using (_channel.PushScope<PropagatingToEcsScope<BothWays>>())
            Assert.False(policy.ShouldEcsCopyToGame(default));
    }

    /// <summary>
    /// A component that says nothing still has no policy, which is what the caller reads as "no rule".
    /// </summary>
    [Fact]
    public void A_component_that_says_nothing_is_refused()
    {
        Assert.Throws<ArgumentException>(() => _directory.ForData(typeof(Entity)));
    }

    /// <summary>The first factory it is built with that supports a component gives that component's policy.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_first_supporting_factory_in_construction_order_wins(bool allowingFirst)
    {
        var allowing = new FuncDataPolicyFactory<Entity>(_ => true, _ => true, _ => true, _ => true);
        var refusing = new FuncDataPolicyFactory<Entity>(_ => false, _ => false, _ => false, _ => false);
        IMappingDataPolicyFactory[] factories = allowingFirst ? [allowing, refusing] : [refusing, allowing];

        var policy = new MappingPolicyDirectory(_channel, factories, []).ForData(typeof(BothWays));

        Assert.Equal(allowingFirst, policy.CanSetFromApi(default));
        Assert.Equal(allowingFirst, policy.ShouldEcsCopyToGame(default));
    }
}
