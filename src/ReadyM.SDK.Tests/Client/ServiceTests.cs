using Friflo.Engine.ECS;
using ReadyM.Api.DI;
using Friflo.Engine.ECS.Systems;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Services;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What [Service] makes of a class: one instance the container hands out by name, and an update a
/// game can call without knowing what it is called.
/// </summary>
public class ServiceTests : ClientSdkTest
{
    [Fact]
    public void The_client_binds_its_services_before_the_last_mod_seals_the_schedule()
    {
        Container.Resolve<ModSystemUpdates>();
        var schedule = Container.Resolve<ServiceSchedule>();
        Assert.Same(Container.Resolve<Counting>(), schedule.Find(ServiceKey.Of(typeof(Counting))));
        schedule.SealStartup();
        Frame();
        Assert.Equal(1, Container.Resolve<Counting>().Ticks);
    }

    [Fact]
    public void Scripts_can_open_the_same_live_world_query_as_the_client()
    {
        var provider = Assert.IsAssignableFrom<ReadyM.SDK.Chunks.IChunkQueryProvider>(Entities);
        Entities.Create<World>();
        var count = 0;
        foreach (var world in provider.QueryViews<WorldView>())
            count++;
        Assert.Equal(1, count);
    }

    [Fact]
    public void A_service_is_one_instance_anything_can_ask_for()
    {
        Assert.Same(Container.Resolve<Counting>(), Container.Resolve<Counting>());
    }

    /// <summary>Which is what lets one service be handed another, rather than reaching for a static.</summary>
    [Fact]
    public void A_service_is_handed_the_services_it_asked_for()
    {
        var counting = Container.Resolve<Counting>();
        var auditing = Container.Resolve<Auditing>();

        ((IUpdatingService)counting).Update(new UpdateTime(0.5f, 10f));
        ((IUpdatingService)auditing).Update(new UpdateTime(0.5f, 10f));

        Assert.Equal(1, auditing.Seen);
    }

    /// <summary>
    /// A service with nothing to run is still registered: holding one instance of something is
    /// reason enough to declare it.
    /// </summary>
    [Fact]
    public void A_service_with_nothing_to_run_is_still_one_instance()
    {
        Container.Resolve<Settings>().Difficulty = 5;

        Assert.Equal(5, Container.Resolve<Settings>().Difficulty);
    }

    /// <summary>A game updates what it is handed rather than naming any of them.</summary>
    [Fact]
    public void A_game_updates_what_it_was_handed()
    {
        foreach (var service in Container.ResolveAll<IUpdatingService>())
            service.Update(new UpdateTime(0.5f, 10f));

        Assert.Equal(1, Container.Resolve<Counting>().Ticks);
        Assert.Equal(0.5f, Container.Resolve<Regeneration>().Healed);
    }

    /// <summary>
    /// A game's loop hands every service its update all the same. A disabled one is what does
    /// nothing with it, so nothing has to be resolved again when it comes back.
    /// </summary>
    [Fact]
    public void A_disabled_service_sits_out_the_games_loop()
    {
        Entities.Create<World>();
        var root = new SystemRoot(Store);
        root.Add(Container.Resolve<ModSystemGate>());
        root.Add(Container.Resolve<ModSystemUpdates>());

        Container.Resolve<IServices>().Disable<Counting>();
        root.Update(new UpdateTick(0.5f, 10f));

        Assert.Equal(0, Container.Resolve<Counting>().Ticks);
        Assert.Equal(0.5f, Container.Resolve<Regeneration>().Healed);
    }

    [Fact]
    public void A_game_is_not_handed_a_service_with_nothing_to_update()
    {
        Assert.DoesNotContain(Container.ResolveAll<IUpdatingService>(), service => service is Settings);
    }

    /// <summary>
    /// The whole client path: the game's loop updates the group, the group updates the services, and
    /// the clock it puts together is the one a service reads.
    /// </summary>
    [Fact]
    public void A_games_loop_updates_every_declared_service()
    {
        Entities.Create<World>();

        var root = new SystemRoot(Store);

        root.Add(Container.Resolve<ModSystemGate>());
        root.Add(Container.Resolve<ModSystemUpdates>());

        root.Update(new UpdateTick(0.5f, 10f));
        root.Update(new UpdateTick(0.25f, 10.25f));

        var recording = Container.Resolve<Recording>();

        Assert.Equal(2, Container.Resolve<Counting>().Ticks);
        Assert.Equal(0.25f, recording.Last.DeltaTime);
        Assert.Equal(10.25f, recording.Last.Elapsed);

        // Zero on the first update, so "every thirtieth" runs on the first and then every thirtieth.
        Assert.Equal(1ul, recording.Last.Ticks);
    }

    /// <summary>
    /// Nothing runs while the world is absent, and a skipped update is not counted: the spacing is
    /// in updates a service saw.
    /// </summary>
    [Fact]
    public void Nothing_runs_or_counts_while_the_world_is_absent()
    {
        var root = new SystemRoot(Store);

        root.Add(Container.Resolve<ModSystemGate>());
        root.Add(Container.Resolve<ModSystemUpdates>());
        root.Update(new UpdateTick(0.5f, 10f));

        Assert.Equal(0, Container.Resolve<Counting>().Ticks);
    }

    [Fact]
    public void The_clock_a_service_reads_is_the_one_it_was_updated_with()
    {
        var regeneration = Container.Resolve<Regeneration>();

        ((IUpdatingService)regeneration).Update(new UpdateTime(0.25f, 1f));
        ((IUpdatingService)regeneration).Update(new UpdateTime(0.25f, 2f));

        Assert.Equal(0.5f, regeneration.Healed);
    }
}
