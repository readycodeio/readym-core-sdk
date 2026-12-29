using System.Reflection;
using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Client.Mapping;

namespace ReadyM.SDK.Tests.Client;

/// <summary>The client's dispatch: the registry on the api's creates and the world's deletes, once started.</summary>
public class ClientEntityLifecycleTests : ClientSdkTest
{
    // A second api over the harness's world, which no lifecycle listens to yet
    private ClientEntityApi UnheardApi()
        => new(Store, new FailOnErrorLogger<ClientEntityApi>(), Container.Resolve<ReadyM.Api.ECS.Worlds.ArchetypeRegistry>(),
            Container.Resolve<ReadyM.Api.ECS.Worlds.ArchetypeRegistry>(), new ShapeMappingRegistry([], new FailOnErrorLogger()));

    private ClientEntityLifecycle Lifecycle(ClientEntityApi api)
        => new(api, Store, Container.Resolve<EntityHandlerRegistry>());

    [Fact]
    public void A_created_entity_has_run_its_create_handler()
        => Assert.Equal(3, Entities.Create<Crateload>().Chalk);

    [Fact]
    public void Creating_before_the_lifecycle_starts_throws_naming_StartEntityLifecycle()
    {
        var entities = new ClientEntities(Store, UnheardApi());

        var thrown = Assert.Throws<InvalidOperationException>(() => entities.Create<Crateload>());

        Assert.Contains("StartEntityLifecycle", thrown.Message);
    }

    [Fact]
    public void Starting_twice_throws()
    {
        using var lifecycle = Lifecycle(UnheardApi());
        lifecycle.Start();

        Assert.Throws<InvalidOperationException>(lifecycle.Start);
    }

    [Fact]
    public void Starting_after_dispose_throws()
    {
        var lifecycle = Lifecycle(UnheardApi());
        lifecycle.Dispose();

        Assert.Throws<ObjectDisposedException>(lifecycle.Start);
    }

    [Fact]
    public void A_disposed_lifecycle_runs_nothing_more()
    {
        var api = UnheardApi();
        var lifecycle = Lifecycle(api);
        lifecycle.Start();
        lifecycle.Dispose();
        lifecycle.Dispose();

        Assert.Throws<InvalidOperationException>(() => new ClientEntities(Store, api).Create<Crateload>());
    }

    [Fact]
    public void A_disposed_lifecycle_runs_no_delete_handlers()
    {
        // A world of its own, so the harness's lifecycle does not hear this delete
        var store = new EntityStore();
        using var archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(store, new FailOnErrorLogger(), ScannedArchetypes.All(), []);
        archetypes.SetThread(Thread.CurrentThread);
        var api = new ClientEntityApi(store, new FailOnErrorLogger<ClientEntityApi>(), archetypes, archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        var lifecycle = new ClientEntityLifecycle(api, store, Container.Resolve<EntityHandlerRegistry>());
        lifecycle.Start();
        var crate = new ClientEntities(store, api).Create<Crateload>();
        lifecycle.Dispose();

        var buffer = store.GetCommandBuffer();
        buffer.DeleteEntity(EntityHandle.Of(crate).RawEntity.Id);
        buffer.Playback();

        Assert.Empty(Container.Resolve<Ledger>().Order);
    }

    // The client runs its handlers through ClientEntityLifecycle alone, so its ArchetypeRegistry's events stay unheard
    [Fact]
    public void The_ArchetypeRegistry_events_have_no_SDK_subscriber_and_a_create_runs_its_handler_once()
    {
        var archetypes = Container.Resolve<ReadyM.Api.ECS.Worlds.ArchetypeRegistry>();
        var turnstile = Container.Resolve<Turnstile>();

        Entities.Create<Ticketed>();

        Assert.Null(Subscribers(archetypes, nameof(archetypes.EntityCreated)));
        Assert.Null(Subscribers(archetypes, nameof(archetypes.EntityDeleting)));
        Assert.Equal(1, turnstile.Inside);
    }

    // A field-like event's delegate, which only its declaring class can read
    private static object? Subscribers(ReadyM.Api.ECS.Worlds.ArchetypeRegistry archetypes, string name)
    {
        var field = typeof(ReadyM.Api.ECS.Worlds.ArchetypeRegistry).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        return field.GetValue(archetypes);
    }
}
