using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// Moving a value between the ECS and a game object at a sync point. The direction is the
/// component's policy to decide, and pushing is what marks an overridden value as shown.
/// </summary>
public class ShapeMappingTests : ClientSdkTest
{
    /// <summary>Stands in for whatever the game holds the value in.</summary>
    private sealed class Dial
    {
        public int Reading { get; set; }
    }

    private sealed class Registration(Action<IShapeMappingRegistry> register) : IShapeMappingRegistration
    {
        public void Register(IShapeMappingRegistry registry) => register(registry);
    }

    private ShapeMappingRegistry _mappings = new([], new FailOnErrorLogger());

    private void Register(Action<IShapeMappingRegistry> register)
        => _mappings = new ShapeMappingRegistry([new Registration(register)], new FailOnErrorLogger());

    private void Mapped()
        => Register(registry => registry.For<Telemetry, Dial>()
            .Map(Telemetry.Field.Ticks,
                 pull: (ref int ticks, Dial dial) => ticks = dial.Reading,
                 push: (ticks, dial) => dial.Reading = ticks));

    private static T As<T>(in T shape, IEntityApi api) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(EntityHandle.Of(shape).RawEntity, api) };

    private static bool OverriddenOf(Rig rig)
        => EntityHandle.Of(rig).GetComponent<TelemetryComponent>().ChangedFromApi;

    private static Roster AsRoster(Rig rig, IEntityApi api)
        => new EntityHandle(EntityHandle.Of(rig).RawEntity, api).As<Roster>();

    /// <summary>Stands in for whatever the game holds a list of values in.</summary>
    private sealed class Squad
    {
        public List<int> Ids { get; } = [];
    }

    private void MappedRoster()
        => Register(registry => registry.For<Roster, Squad>()
            .Map(
                Roster.Field.Members,
                pull: (members, squad) =>
                {
                    members.Clear();

                    foreach (var id in squad.Ids)
                        members.Add(id);
                },
                push: (members, squad) =>
                {
                    squad.Ids.Clear();

                    for (var i = 0; i < members.Count; i++)
                        squad.Ids.Add(members.Get(i));
                }));

    /// <summary>A collection is never handed over, so what the handler works is the wrapper over the entity.</summary>
    [Fact]
    public void A_collection_is_read_out_of_the_game_through_its_members()
    {
        MappedRoster();

        var rig = Entities.Create<Rig>();
        var squad = new Squad { Ids = { 3, 4 } };

        Assert.True(AsRoster(rig, Deciding(ecsDrives: false)).Pull(Roster.Field.Members, squad));

        Assert.Equal(2, rig.MembersCount);
        Assert.Equal(3, rig.GetMembers(0));
        Assert.Equal(4, rig.GetMembers(1));
    }

    [Fact]
    public void And_shown_to_the_game_the_same_way()
    {
        MappedRoster();

        var rig = Entities.Create<Rig>();
        var squad = new Squad();

        rig.AddMembers(9);

        Assert.True(AsRoster(rig, Deciding(ecsDrives: true)).Push(Roster.Field.Members, squad));
        Assert.Equal([9], squad.Ids);
    }

    /// <summary>The game does not drive it, so there is nothing to read back out of it.</summary>
    [Fact]
    public void A_collection_the_ecs_drives_is_not_pulled()
    {
        MappedRoster();

        var rig = Entities.Create<Rig>();

        Assert.False(AsRoster(rig, Deciding(ecsDrives: true))
            .Pull(Roster.Field.Members, new Squad { Ids = { 1 } }));

        Assert.Equal(0, rig.MembersCount);
    }

    /// <summary>Pulling the value a shape is indexed by moves it in that index, like any other write to it.</summary>
    [Fact]
    public void A_pulled_index_value_moves_the_entity_in_the_index()
    {
        Register(registry => registry.For<Berth, Dial>()
            .Map(Berth.Field.Slot, (ref int slot, Dial dial) => slot = dial.Reading));

        var docked = Entities.Create<Docked>();

        Assert.True(As(docked, Deciding(ecsDrives: false)).Pull(Berth.Field.Slot, new Dial { Reading = 9 }));

        Assert.False(Entities.TryLookup<Berth, int>(0, out _));
        Assert.True(Entities.TryLookup<Berth, int>(9, out var found));
        Assert.Equal(9, found.Slot);
    }

    [Fact]
    public void The_ecs_value_reaches_the_game_when_it_drives()
    {
        Mapped();

        var rig = Entities.Create<Rig>();
        var dial = new Dial();

        rig.Ticks = 7;

        Assert.True(As(rig, Deciding(ecsDrives: true)).Push(Telemetry.Field.Ticks, dial));
        Assert.Equal(7, dial.Reading);
    }

    [Fact]
    public void The_game_value_reaches_the_ecs_when_it_drives()
    {
        Mapped();

        var rig = Entities.Create<Rig>();
        var dial = new Dial { Reading = 3 };

        Assert.True(As(rig, Deciding(ecsDrives: false)).Pull(Telemetry.Field.Ticks, dial));
        Assert.Equal(3, rig.Ticks);
    }

    /// <summary>The other direction is refused rather than silently doing the wrong thing.</summary>
    [Fact]
    public void Neither_direction_runs_against_the_policy()
    {
        Mapped();

        var rig = Entities.Create<Rig>();
        var dial = new Dial { Reading = 3 };

        Assert.False(As(rig, Deciding(ecsDrives: true)).Pull(Telemetry.Field.Ticks, dial));
        Assert.False(As(rig, Deciding(ecsDrives: false)).Push(Telemetry.Field.Ticks, dial));
        Assert.Equal(0, rig.Ticks);
        Assert.Equal(3, dial.Reading);
    }

    /// <summary>
    /// An override is the one thing that pushes on an entity the game otherwise drives, and the
    /// push is what clears the flag. Nothing asks the mod to.
    /// </summary>
    [Fact]
    public void An_override_pushes_once_and_then_stops()
    {
        Mapped();

        var rig = Entities.Create<Rig>();
        var dial = new Dial();
        var driving = Deciding(ecsDrives: false);

        As(rig, driving).Override(Telemetry.Field.Ticks, 42);

        Assert.True(OverriddenOf(rig));
        Assert.True(As(rig, driving).Push(Telemetry.Field.Ticks, dial));
        Assert.Equal(42, dial.Reading);

        Assert.False(OverriddenOf(rig));
        Assert.False(As(rig, driving).Push(Telemetry.Field.Ticks, dial));
    }

    /// <summary>Until it is pushed, the game must not report over the value the mod just claimed.</summary>
    [Fact]
    public void An_override_holds_off_the_game()
    {
        Mapped();

        var rig = Entities.Create<Rig>();
        var driving = Deciding(ecsDrives: false);

        As(rig, driving).Override(Telemetry.Field.Ticks, 42);

        Assert.False(As(rig, driving).Pull(Telemetry.Field.Ticks, new Dial { Reading = 3 }));
        Assert.Equal(42, rig.Ticks);
    }

    /// <summary>
    /// The plain setter is the game reporting what it did, and it must not report over a value the
    /// mod has claimed but the game has not been shown yet.
    /// </summary>
    [Fact]
    public void An_override_holds_off_a_plain_write()
    {
        Mapped();

        var rig = Entities.Create<Rig>();
        var driving = Deciding(ecsDrives: false);
        var claimed = As(rig, driving);

        claimed.Override(Telemetry.Field.Ticks, 42);
        claimed.Ticks = 3;

        Assert.Equal(42, rig.Ticks);

        // Once the game has been shown it, the game drives it again.
        claimed.Push(Telemetry.Field.Ticks, new Dial());
        claimed.Ticks = 3;

        Assert.Equal(3, rig.Ticks);
    }

    // -- a value the game owns outright -------------------------------------------------------------

    /// <summary>A value the game owns: no push, which the shape's own Replication would also say.</summary>
    private void MappedFromGameOnly()
        => Register(registry => registry.For<Telemetry, Dial>()
            .Map(Telemetry.Field.Ticks, (ref int ticks, Dial dial) => ticks = dial.Reading));

    [Fact]
    public void A_value_the_game_owns_still_reaches_the_ecs()
    {
        MappedFromGameOnly();

        var rig = Entities.Create<Rig>();

        Assert.True(As(rig, Deciding(ecsDrives: false)).Pull(Telemetry.Field.Ticks, new Dial { Reading = 4 }));
        Assert.Equal(4, rig.Ticks);
    }

    /// <summary>There is nothing to show the game, so the push says so rather than pretending it happened.</summary>
    [Fact]
    public void A_value_the_game_owns_cannot_be_pushed()
    {
        MappedFromGameOnly();

        var rig = Entities.Create<Rig>();

        Assert.False(As(rig, Deciding(ecsDrives: true)).Push(Telemetry.Field.Ticks, new Dial()));
    }

    [Fact]
    public void A_context_nothing_mapped_moves_nothing()
    {
        Mapped();

        var rig = Entities.Create<Rig>();

        Assert.False(As(rig, Deciding(ecsDrives: true)).Push(Telemetry.Field.Ticks, "not a dial"));
    }

    // -- a correspondence that spans the shape's values ---------------------------------------------

    /// <summary>Stands in for a game object read or written in one go.</summary>
    private sealed class Panel
    {
        public int Ticks { get; set; }

        public float Load { get; set; }
    }

    private void MappedWhole()
        => Register(registry => registry.For<Telemetry, Panel>()
            .Map(Telemetry.Field.All,
                 pull: (telemetry, panel) =>
                 {
                     telemetry.Ticks = panel.Ticks;
                     telemetry.Load = panel.Load;
                 },
                 push: (telemetry, panel) =>
                 {
                     panel.Ticks = telemetry.Ticks;
                     panel.Load = telemetry.Load;
                 }));

    private static Telemetry AsTelemetry(Rig rig, IEntityApi api)
        => new EntityHandle(EntityHandle.Of(rig).RawEntity, api).As<Telemetry>();

    [Fact]
    public void A_shape_wide_push_shows_the_game_every_value()
    {
        MappedWhole();

        var rig = Entities.Create<Rig>();
        var panel = new Panel();

        rig.Ticks = 5;
        rig.Load = 0.5f;

        Assert.True(AsTelemetry(rig, Deciding(ecsDrives: true)).Push(Telemetry.Field.All, panel));
        Assert.Equal(5, panel.Ticks);
        Assert.Equal(0.5f, panel.Load);
    }

    [Fact]
    public void A_shape_wide_pull_reads_every_value_back()
    {
        MappedWhole();

        var rig = Entities.Create<Rig>();
        var panel = new Panel { Ticks = 9, Load = 1.5f };

        Assert.True(AsTelemetry(rig, Deciding(ecsDrives: false)).Pull(Telemetry.Field.All, panel));
        Assert.Equal(9, rig.Ticks);
        Assert.Equal(1.5f, rig.Load);
    }

    /// <summary>One value claimed is enough to push the shape, and the push releases the whole of it.</summary>
    [Fact]
    public void A_shape_wide_push_releases_the_claim()
    {
        MappedWhole();

        var rig = Entities.Create<Rig>();
        var driving = Deciding(ecsDrives: false);

        AsTelemetry(rig, driving).Override(Telemetry.Field.Ticks, 42);

        Assert.True(OverriddenOf(rig));
        Assert.True(AsTelemetry(rig, driving).Push(Telemetry.Field.All, new Panel()));
        Assert.False(OverriddenOf(rig));

        // And with nothing claimed, the game drives it again.
        Assert.False(AsTelemetry(rig, driving).Push(Telemetry.Field.All, new Panel()));
    }

    // -- when the registry may be written and read ---------------------------------------------------

    [Fact]
    public void Nothing_registers_once_the_registry_is_built()
    {
        IShapeMappingRegistry registry = new ShapeMappingRegistry([], new FailOnErrorLogger());

        Assert.Throws<InvalidOperationException>(() => registry.For<Telemetry, Dial>());
    }

    [Fact]
    public void A_scope_a_registration_kept_maps_nothing_later()
    {
        IShapeMappingScope<Telemetry, Panel>? telemetry = null;
        IShapeMappingScope<Roster, Squad>? roster = null;
        _ = new ShapeMappingRegistry(
        [
            new Registration(registry =>
            {
                telemetry = registry.For<Telemetry, Panel>();
                roster = registry.For<Roster, Squad>();
            })
        ], new FailOnErrorLogger());

        Assert.Throws<InvalidOperationException>(
            () => telemetry!.Map(Telemetry.Field.Ticks, (ref int ticks, Panel panel) => ticks = panel.Ticks));
        Assert.Throws<InvalidOperationException>(() => telemetry!.Map(Telemetry.Field.All, pull: (_, _) => { }));
        Assert.Throws<InvalidOperationException>(() => roster!.Map(Roster.Field.Members, pull: (_, _) => { }));
    }

    [Fact]
    public void Nothing_is_read_while_the_registrations_run()
    {
        var ran = false;
        _ = new ShapeMappingRegistry(
        [
            new Registration(registry =>
            {
                var building = (ShapeMappingRegistry)registry;

                Assert.Throws<InvalidOperationException>(
                    () => building.Find<int, Dial>(Telemetry.Field.Ticks.Access));
                Assert.Throws<InvalidOperationException>(
                    () => building.FindShape<Telemetry, Panel>(Telemetry.Field.All.Access));
                Assert.Throws<InvalidOperationException>(
                    () => building.FindPull<int, Squad>(Roster.Field.Members.Value));
                Assert.Throws<InvalidOperationException>(
                    () => building.FindPush<int, Squad>(Roster.Field.Members.Value));
                ran = true;
            })
        ], new FailOnErrorLogger());

        Assert.True(ran);
    }

    [Fact]
    public void A_registration_in_the_container_reaches_the_entity_api()
    {
        using var container = new ClientContainer();
        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        var store = new EntityStore();
        using var archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(store, new FailOnErrorLogger(), ScannedArchetypes.All(), []);
        archetypes.SetThread(Thread.CurrentThread);
        container.RegisterSingleton(store);
        container.RegisterSingleton(archetypes);
        container.RegisterSingleton<IArchetypeNames>(archetypes);
        container.RegisterSingleton<IRpcClient>(new FakeRpcClient());
        container.RegisterSingleton<IShapeMappingRegistration>(new Registration(registry => registry.For<Telemetry, Dial>()
            .Map(Telemetry.Field.Ticks, (ref int ticks, Dial dial) => ticks = dial.Reading)));

        container.RegisterSdk();
        container.StartEntityLifecycle();
        var rig = container.Resolve<IEntities>().Create<Rig>();

        Assert.True(rig.Pull(Telemetry.Field.Ticks, new Dial { Reading = 6 }));
        Assert.Equal(6, rig.Ticks);
    }

    private sealed class ClientContainer : DependencyContainerBase;

    /// <summary>A client api over the same world whose component policy decides the direction, as a client's policies would.</summary>
    private ClientEntityApi Deciding(bool ecsDrives)
        => new(
            Store,
            new FailOnErrorLogger<ClientEntityApi>(),
            Container.Resolve<ReadyM.Api.ECS.Worlds.ArchetypeRegistry>(),
            Container.Resolve<ReadyM.Api.ECS.Worlds.ArchetypeRegistry>(),
            _mappings,
            new Directory(new Policy { GameCopiesIn = !ecsDrives, SetsFromApi = !ecsDrives }));
}
