using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Lua;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Archetypes;

/// <summary>One container's entity handlers and native inits, as the registry built from its registrations runs them.</summary>
public class EntityHandlerRegistryTests : ClientSdkTest
{
    private sealed class Container : DependencyContainerBase;

    /// <summary>What the handlers ran, in order.</summary>
    private sealed class Log
    {
        public List<string> Entries { get; } = [];
    }

    /// <summary>How many of a handler's dependency were built.</summary>
    private sealed class Tally
    {
        public int Built { get; set; }
    }

    private sealed class Counted
    {
        public Counted(Tally tally) => tally.Built++;
    }

    private sealed class First(Log log) : CreateHandlerRegistration(StampedAccessors.Components, declaredByShape: false)
    {
        protected internal override void Run(in EntityHandle handle) => log.Entries.Add("first");
    }

    private sealed class Second(Log log) : CreateHandlerRegistration(StampedAccessors.Components, declaredByShape: false)
    {
        protected internal override void Run(in EntityHandle handle) => log.Entries.Add("second");
    }

    private sealed class CountedOne(Counted counted) : CreateHandlerRegistration(StampedAccessors.Components, declaredByShape: false)
    {
        public Counted Counted { get; } = counted;

        protected internal override void Run(in EntityHandle handle)
        {
        }
    }

    private sealed class CountedTwo(Counted counted) : CreateHandlerRegistration(StampedAccessors.Components, declaredByShape: false)
    {
        public Counted Counted { get; } = counted;

        protected internal override void Run(in EntityHandle handle)
        {
        }
    }

    private sealed class Created(string name, bool declaredByShape, Log log)
        : CreateHandlerRegistration(StampedAccessors.Components, declaredByShape)
    {
        protected internal override void Run(in EntityHandle handle) => log.Entries.Add(name);
    }

    private sealed class Deleted(string name, bool declaredByShape, Log log)
        : DeleteHandlerRegistration(StampedAccessors.Components, declaredByShape)
    {
        protected internal override void Run(in EntityHandle handle) => log.Entries.Add(name);
    }

    private sealed class Native(Log log) : NativeInitRegistration
    {
        public override Type Component => typeof(StampedComponent);

        public override void Init(in EntityHandle handle) => log.Entries.Add("native");

        public override void InitIfPresent(int entityId, IComponentsById components) => log.Entries.Add("native");
    }

    private EntityHandle Stamped()
    {
        var entity = Store.CreateEntity();
        entity.AddComponent(new StampedComponent());
        return new EntityHandle(entity.RawEntity, Api);
    }

    private static Container With(Action<Container> register)
    {
        var container = new Container();
        container.Init();
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        container.RegisterSingleton<Log>();
        container.RegisterSingleton<EntityHandlerRegistry>();
        register(container);
        return container;
    }

    [Fact]
    public void Lua_shape_handlers_run_in_shape_order_until_the_mod_stops()
    {
        var log = new Log();
        using var container = With(services =>
        {
            services.RegisterSingleton<CreateHandlerRegistration>(new Created("watch create", false, log));
            services.RegisterSingleton<DeleteHandlerRegistration>(new Deleted("watch delete", false, log));
        });
        var handle = Stamped();
        EntityHandlerRegistry registry;
        using (var mod = new LuaMod("Hooks", AppContext.BaseDirectory, new LuaTypes([typeof(Stamped).Assembly]), new FailOnErrorLogger()))
        {
            mod.Globals["record"] = new Action<string>(log.Entries.Add);
            var shape = new LuaShape("Stamped", true, []) { Type = typeof(Stamped), Bindings = mod.Bindings };
            shape["OnCreated"] = mod.RunForTests("return function(self) self.Mark = 17 record('create') end")[0];
            shape["OnDeleted"] = mod.RunForTests("return function(self) assert(self.Mark == 17) record('delete') end")[0];
            mod.Declared.Add(shape);
            mod.Bind(shape);
            mod.Register<EntityHandlerRegistryTests>(container);
            registry = container.Resolve<EntityHandlerRegistry>();
            registry.RunCreateHandlers(handle);
            registry.Deleting(handle);
        }
        registry.RunCreateHandlers(handle);
        registry.Deleting(handle);

        Assert.Equal(["create", "watch create", "watch delete", "delete", "watch create", "watch delete"], log.Entries);
    }

    [Fact]
    public void Failed_registration_detaches_already_registered_shape_handlers()
    {
        using var container = With(_ => { });
        using var mod = new LuaMod("Hooks", AppContext.BaseDirectory, new LuaTypes([typeof(Stamped).Assembly]), new FailOnErrorLogger());
        var first = new LuaShape("Stamped", true, []) { Type = typeof(Stamped), Bindings = mod.Bindings };
        var second = new LuaShape("Wanderer", false, []) { Type = typeof(Wanderer), Bindings = mod.Bindings };
        var calls = 0;
        mod.Globals["record"] = new Action(() => calls++);
        first["OnCreated"] = mod.RunForTests("return function(self) record() end")[0];
        second["OnCreated"] = 42;
        mod.Declared.AddRange([first, second]);
        mod.Bind(first);
        mod.Bind(second);

        Assert.Throws<ArgumentException>(() => mod.Register<EntityHandlerRegistryTests>(container));
        container.Resolve<EntityHandlerRegistry>().RunCreateHandlers(Stamped());
        Assert.Equal(0, calls);
        Assert.Empty(mod.Bindings.Shapes);
    }

    [Fact]
    public void Two_containers_run_only_their_own_handlers()
    {
        using var one = With(container => container.RegisterSingleton<CreateHandlerRegistration, First>());
        using var two = With(container => container.RegisterSingleton<CreateHandlerRegistration, Second>());
        var handle = Stamped();

        one.Resolve<EntityHandlerRegistry>().RunCreateHandlers(handle);
        two.Resolve<EntityHandlerRegistry>().RunCreateHandlers(handle);

        Assert.Equal(["first"], one.Resolve<Log>().Entries);
        Assert.Equal(["second"], two.Resolve<Log>().Entries);
    }

    [Fact]
    public void A_handlers_dependency_is_built_once_with_the_registry()
    {
        using var container = With(container =>
        {
            container.RegisterSingleton<Tally>();
            container.RegisterSingleton<Counted>();
            container.RegisterSingleton<CreateHandlerRegistration, CountedOne>();
            container.RegisterSingleton<CreateHandlerRegistration, CountedTwo>();
        });

        var registry = container.Resolve<EntityHandlerRegistry>();
        Assert.Equal(1, container.Resolve<Tally>().Built);

        registry.RunCreateHandlers(Stamped());
        Assert.Equal(1, container.Resolve<Tally>().Built);
    }

    [Fact]
    public void A_registration_made_twice_is_one_handler()
    {
        using var container = With(container =>
        {
            container.RegisterSingleton<CreateHandlerRegistration, First>();
            container.RegisterSingleton<CreateHandlerRegistration, First>();
        });

        container.Resolve<EntityHandlerRegistry>().RunCreateHandlers(Stamped());

        Assert.Equal(["first"], container.Resolve<Log>().Entries);
    }

    [Fact]
    public void Two_handlers_a_shape_declares_for_one_event_throw_naming_it()
    {
        var log = new Log();

        var thrown = Assert.Throws<InvalidOperationException>(() => new EntityHandlerRegistry(
            [new Created("one", declaredByShape: true, log), new Created("two", declaredByShape: true, log)], [], [], new FailOnErrorLogger()));

        Assert.Contains(nameof(StampedComponent), thrown.Message);
    }

    [Fact]
    public void On_create_the_shapes_handler_runs_before_a_watchers()
    {
        var log = new Log();
        var registry = new EntityHandlerRegistry(
            [new Created("watcher", declaredByShape: false, log), new Created("shape", declaredByShape: true, log)], [], [], new FailOnErrorLogger());

        registry.RunCreateHandlers(Stamped());

        Assert.Equal(["shape", "watcher"], log.Entries);
    }

    [Fact]
    public void On_delete_the_shapes_handler_runs_after_a_watchers()
    {
        var log = new Log();
        var registry = new EntityHandlerRegistry(
            [], [new Deleted("shape", declaredByShape: true, log), new Deleted("watcher", declaredByShape: false, log)], [], new FailOnErrorLogger());

        registry.Deleting(Stamped());

        Assert.Equal(["watcher", "shape"], log.Entries);
    }

    [Fact]
    public void Native_inits_run_before_the_create_handlers()
    {
        var log = new Log();
        var registry = new EntityHandlerRegistry([new Created("shape", declaredByShape: true, log)], [], [new Native(log)], new FailOnErrorLogger());

        registry.Created(Stamped(), StampedAccessors.Components);

        Assert.Equal(["native", "shape"], log.Entries);
    }
}
