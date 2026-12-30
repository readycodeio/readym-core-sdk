using ReadyM.SDK.Client;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using ReadyM.SDK.Archetypes.Core;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// One world and the V1 client services over it, per test.
/// </summary>
/// <remarks>
/// The container holds only what a mod needs to reach entities: the store, the entity API that
/// resolves handles against it, and the entity service. Attributed archetypes, mixins and tags are
/// meant to be discovered when a mod loads, which is not written yet, so the fixtures under
/// <c>Fixtures/</c> stand in for the generated code and nothing registers them.
/// </remarks>
public abstract class ClientSdkTest : IDisposable
{
    private readonly TestContainer _container;

    private readonly ReadyM.Api.ECS.Worlds.ArchetypeRegistry _archetypes;

    protected ClientSdkTest(ILogger? logger = null)
    {
        _container = new TestContainer();
        _container.Init();

        // Init wires ILogger<> to Logger<>, which needs a factory to come from. A game supplies a
        // real one; nothing here reads the output, so a null one keeps the graph resolvable.
        _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        _container.RegisterSingleton(logger ?? new FailOnErrorLogger());

        // The test assembly's entity handlers, native inits and services, and what runs them, as the client's scan and
        // RegisterSdk register them; this harness builds the graph by hand
        GeneratedShapes.RegisterEntityHandlersFixMe(_container, typeof(ClientSdkTest).Assembly);
        GeneratedShapes.RegisterServicesFixMe(_container, typeof(ClientSdkTest).Assembly);
        _container.RegisterSingleton<EntityHandlerRegistry>();
        _container.RegisterSingleton<ClientEntityLifecycle>();
        _container.RegisterSingleton<ServiceSwitchboard>();
        _container.RegisterSingleton<ServiceSchedule>();
        _container.RegisterMapping<IServices, ServiceSwitchboard>();
        _container.RegisterSingleton<ModSystemGate>();
        _container.RegisterSingleton<ModSystemUpdates>();

        // The shapes' archetypes, as a game's ArchetypeRegistry holds them
        var world = new EntityStore();
        _archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(world, new FailOnErrorLogger(), ScannedArchetypes.All(), []);
        _archetypes.SetThread(Thread.CurrentThread);

        _container.RegisterSingleton(world);
        _container.RegisterSingleton(_archetypes);
        _container.RegisterSingleton<IArchetypeNames>(_archetypes);
        _container.RegisterSingleton<PredictionDeltaHooks>();
        _container.RegisterSingleton<GuessedValueRegistry>();
        _container.RegisterSingleton<PredictedRaiseRegistry>();
        _container.RegisterSingleton<ShapeMappingRegistry>();
        _container.RegisterSingleton<ClientEntityApi>();
        _container.RegisterMapping<IEntityApi, ClientEntityApi>();
        _container.RegisterSingleton<IEntities, ClientEntities>();

        _container.StartEntityLifecycle();

        Store = _container.Resolve<EntityStore>();
        Api = (IClientEntityApi)_container.Resolve<IEntityApi>();
        Entities = _container.Resolve<IEntities>();
        DeltaHooks = _container.Resolve<PredictionDeltaHooks>();
        PredictedRaises = _container.Resolve<PredictedRaiseRegistry>();
    }

    protected IDependencyContainer Container => _container;

    private SystemRoot? _frames;

    /// <summary>One frame of the services' updates: the switch phase applies what was asked, then the updates run.</summary>
    protected void Frame(float elapsed = 0f)
    {
        if (_frames is null)
        {
            Entities.Create<World>();
            _frames = new SystemRoot(Store);
            _frames.Add(Container.Resolve<ModSystemGate>());
            _frames.Add(Container.Resolve<ModSystemUpdates>());
        }

        _frames.Update(new UpdateTick(0.5f, elapsed));
    }

    protected EntityStore Store { get; }

    internal IClientEntityApi Api { get; }

    protected IEntities Entities { get; }

    internal PredictionDeltaHooks DeltaHooks { get; }

    internal PredictedRaiseRegistry PredictedRaises { get; }

    /// <summary>
    /// Creates an entity carrying exactly what the archetype needs, without naming its components.
    /// </summary>
    /// <remarks>
    /// The typed helpers below write component values directly, which only works for components this
    /// assembly declared. This one goes through the component set, so it also works for an archetype
    /// whose components belong to another assembly.
    /// </remarks>
    protected T Spawn<T>() where T : struct, IArchetypeQueryable
    {
        var archetype = Store.GetArchetype(ClientComponents.Resolve(ComponentsOf<T>()));
        return new T { Handle = new EntityHandle(archetype.CreateEntity().RawEntity, Api) };
    }

    protected Monster SpawnMonster(int level = 1, float hp = 50f, float maxHp = 100f, float x = 0f, float y = 0f)
    {
        var monster = Entities.Create<Monster>();

        monster.Level = level;
        monster.Hp = hp;
        monster.MaxHp = maxHp;
        monster.X = x;
        monster.Y = y;

        return monster;
    }

    /// <summary>Loot is a shape of its own, so asking for it spawns the narrower archetype.</summary>
    protected Chest SpawnChest(int gold = 10, float hp = 20f, float maxHp = 20f, float x = 0f, float y = 0f, int? rarity = null)
    {
        var chest = rarity.HasValue ? Entities.Create<LootedChest>() : Entities.Create<Chest>();

        chest.Gold = gold;
        chest.Hp = hp;
        chest.MaxHp = maxHp;
        chest.X = x;
        chest.Y = y;

        if (rarity.HasValue && chest.TryAs<Loot>(out var loot))
            loot.Rarity = rarity.Value;

        return chest;
    }

    protected Prop SpawnProp(float x = 0f, float y = 0f)
    {
        var prop = Entities.Create<Prop>();

        prop.X = x;
        prop.Y = y;

        return prop;
    }

    /// <summary>Components is an explicit interface implementation, so it is reached through the constraint.</summary>
    protected static ComponentSet ComponentsOf<T>() where T : struct, IArchetypeQueryable => default(T).Components;

    protected int Count<T>(EntityQuery<T> query) where T : struct, IArchetypeQueryable
    {
        var count = 0;
        foreach (var _ in query.Entities()) count++;
        return count;
    }

    public void Dispose()
    {
        _container.Dispose();
        _archetypes.Dispose();
    }

    private sealed class TestContainer : DependencyContainerBase;
}
