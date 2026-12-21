using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Relay.Server.Sdk.Ecs;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Server.Fixtures;
using IComponent = Friflo.Engine.ECS.IComponent;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// A fake relay and the V1 server services over it, per test.
/// </summary>
/// <remarks>
/// Built by hand rather than through a container, because both the api and the component registry
/// are constructed from interop pointer bundles rather than from resolvable dependencies. The two
/// heap kinds are split across the fixture components on purpose, so an ordinary test covers both
/// branches of slot resolution without saying so.
/// </remarks>
public abstract class ServerSdkTest : IDisposable
{
    protected ServerSdkTest()
    {
        Relay = new FakeRelay();

        // Split across both heap kinds on purpose, so an ordinary test covers both branches of
        // slot resolution without saying so.
        Relay.RegisterBlittable<PositionComponent>();
        Relay.RegisterBlittable<RelayMetadataComponent>();
        Relay.RegisterManaged<TicketedComponent>();
        Relay.RegisterIndexed<RelayNetIdComponent, int>();
        Relay.RegisterIndexed<TestAreaScopeComponent, int>();
        // Indexed, but registered the way a game that forgot its key would have.
        Relay.RegisterBlittable<UnkeyedComponent>();
        Relay.RegisterManaged<PatrolComponent>();
        Relay.RegisterManaged<VitalsComponent>();
        Relay.RegisterManaged<NamedComponent>();
        Relay.RegisterBlittable<NpcComponent>();
        Relay.RegisterManaged<BoulderComponent>();
        Relay.RegisterBlittable<SpeedComponent>();
        Relay.RegisterManaged<WealthComponent>();
        Relay.RegisterBlittable<MoodComponent>();

        // Everything else a fixture needs, which is the archetype markers, any component belonging to another assembly
        // and the change components the relay's filter adds. Whatever is already registered above keeps its kind.
        foreach (var component in ComponentsOfEveryFixture())
            Relay.RegisterUnnamed(component);

        Relay.RegisterShapes(typeof(Npc).Assembly);
        Api = Relay.CreateEntityApi();

        // What the managed mod side's scan and bind do: the test assembly's entity handlers, built with the services they
        // take, run on every entity the relay creates, through the shapes' twin's events
        var container = new TestContainer();
        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        GeneratedShapes.RegisterEntityHandlersFixMe(container, typeof(ServerSdkTest).Assembly);
        GeneratedShapes.RegisterServicesFixMe(container, typeof(ServerSdkTest).Assembly);
        container.RegisterSingleton<ServiceSwitchboard>();
        container.RegisterMapping<IServices, ServiceSwitchboard>();
        container.RegisterSingleton<EntityHandlerRegistry>();

        var ecs = new EcsApi(Relay.Components);
        ecs.Bind(Relay.EcsApiBinding);
        container.RegisterSingleton<IEntityApi>(Api);
        container.RegisterSingleton<IComponentsById>(new EcsComponentsById(ecs));
        container.RegisterSingleton(Relay.Shapes);
        container.RegisterSingleton<ServerEntityLifecycle>();
        container.Resolve<ServerEntityLifecycle>().Start();
        Container = container;
        Entities = new ServerEntities(Api);
    }

    /// <summary>
    /// Found rather than listed, so a new fixture does not need remembering here: every shape of this assembly registers
    /// its archetype with the relay, the client's fixtures too.
    /// </summary>
    private static IEnumerable<Type> ComponentsOfEveryFixture()
    {
        var types = typeof(Npc).Assembly.GetTypes();

        var components = types
            .Where(type => type.IsValueType && typeof(IComponent).IsAssignableFrom(type))
            .Concat(types
                .Where(type => type.IsValueType && !type.IsGenericTypeDefinition && typeof(IArchetypeQueryable).IsAssignableFrom(type))
                .SelectMany(shape => ((IArchetypeQueryable)Activator.CreateInstance(shape)!).Components.Types))
            .Distinct()
            .ToList();

        return components.Concat(components.Select(ChangeComponents.Of).OfType<Type>());
    }

    internal FakeRelay Relay { get; }

    /// <summary>The services create handlers resolve out of.</summary>
    protected IDependencyContainer Container { get; }

    public void Dispose()
    {
        ((TestContainer)Container).Dispose();
        Relay.Dispose();
    }

    private sealed class TestContainer : DependencyContainerBase;

    internal ServerEntityApi Api { get; }

    protected IEntities Entities { get; }

    /// <summary>Creates an entity carrying exactly what the archetype needs, without naming its components.</summary>
    protected T Spawn<T>() where T : struct, IArchetypeQueryable
        => Wrap<T>(Relay.Create(ComponentsOf<T>().Types));

    protected T Wrap<T>(RawEntity entity) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(entity, Api) };

    protected static RawEntity IdentityOf<T>(in T archetype) where T : struct, IArchetypeQueryable
        => EntityHandle.Of(archetype).RawEntity;

    /// <summary>Components is an explicit interface implementation, so it is reached through the constraint.</summary>
    protected static ComponentSet ComponentsOf<T>() where T : struct, IArchetypeQueryable => default(T).Components;

    /// <summary>
    /// Counts by walking identities, whatever the shape supports.
    /// </summary>
    /// <remarks>
    /// T is a type parameter here, not a concrete shape, so the foreach binds the general extension
    /// rather than a generated one. Which path a loop takes is decided where the shape is named.
    /// </remarks>
    protected int CountIdentities<T>(EntityQuery<T> query) where T : struct, IArchetypeQueryable
    {
        var count = 0;

        foreach (var _ in query)
            count++;

        return count;
    }
}
