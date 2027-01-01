using System.Runtime.InteropServices;
using DryIoc;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Mapping;
using ReadyM.Api.Mapping.Events;
using ReadyM.Api.Mapping.Policies.Data;
using ReadyM.Api.Mapping.Policies.Event;
using ReadyM.Api.Mapping.Policies.Event.Common;
using ReadyM.Api.Mapping.Tags;
using ReadyM.Api.Tests.Async;
using ReadyM.Api.Tests.TestEvents;

namespace ReadyM.Api.Tests;

public class MappedEventManagerTests
{
    private readonly CapturingLogger _log = new();

    private class TestEventsRegistration : INativeComponentRegistration
    {
        public void Register(INativeComponentRegistry registry)
        {
            registry.RegisterComponent<NativeEventData>();
            registry.RegisterComponent<OwnedNativeEventData>();
        }
    }

    // The id the C++ side sets as T::Id: the event's index in the registry's component types
    private static int NativeEventDataId() => NativeEventDataId<NativeEventData>();

    private static int NativeEventDataId<TEvent>()
        => new NativeComponentRegistry([new TestEventsRegistration()]).GetComponentTypes().IndexOf(typeof(TEvent));

    // The test runs on the ECS thread
    private (NativeMappedEventManager Manager, PendingActionUpdater<CommandBufferSynced> EcsScheduler) GetManager() => GetManager(out _);

    private (NativeMappedEventManager Manager, PendingActionUpdater<CommandBufferSynced> EcsScheduler) GetManager(out Container container)
    {
        container = new Container(rules =>
            rules.With(FactoryMethod.ConstructorWithResolvableArguments)
                .WithDefaultReuse(Reuse.Singleton)
                .WithUseInterpretation()
        );

        container.Register<DataSideChannel>();
        container.Register<IMappingEventPolicyFactory, AlwaysPropagatesEventPolicyFactory>();

        container.Register<NativeMappingPolicyDirectory>();
        container.RegisterMapping<IMappingPolicyDirectory, NativeMappingPolicyDirectory>();
        container.RegisterMapping<IMappingPolicyDirectoryRegistration, NativeMappingPolicyDirectory>();
        container.RegisterMapping<INativeMappingPolicyDirectory, NativeMappingPolicyDirectory>();


        var loggerFactory = LoggerFactory.Create(builder => { builder.AddConsole(); });
        container.RegisterInstance(loggerFactory);
        container.Register(typeof(ILogger<>), typeof(Logger<>), ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        container.RegisterInstance<ILogger>(_log);

        container.Register<INativeComponentRegistration, TestEventsRegistration>();

        container.Register<INativeComponentRegistry, NativeComponentRegistry>();
        container.Register<NativeMappedEventManager>();

        container.RegisterInstance(new EntityStore());
        container.Register<ArchetypeRegistry>();
        container.RegisterMapping<IArchetypeRegistry, ArchetypeRegistry>();
        container.RegisterMapping<IArchetypeNames, ArchetypeRegistry>();

        container.Register<IMappedEntityManager<IntPtr>, MappedEntityManager<IntPtr>>();

        var ecsScheduler = new PendingActionUpdater<CommandBufferSynced>(null!, container.Resolve<ILogger>());
        ecsScheduler.SetThread(Thread.CurrentThread);
        container.RegisterInstance<PendingActionScheduler<CommandBufferSynced>>(ecsScheduler);

        return (container.Resolve<NativeMappedEventManager>(), ecsScheduler);
    }

    /// <summary>Runs on a thread of its own and waits for it, which a task does not promise: a waited task may run inline.</summary>
    private static void OnAnotherThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new InvalidOperationException("The other thread failed", failure);
    }

    [Fact]
    public void ReactsToEcsEvents()
    {
        // Arrange
        var (manager, _) = GetManager();
        var ecsHandled = false;

        manager.RegisterEcsEventHandler<ManagedEventData>(ev =>
        {
            Assert.Equal(5, ev.IntValue);
            ecsHandled = true;
        });

        manager.RegisterGameEventHandler<ManagedEventData>(ev => { Assert.Fail(); });

        // Act
        manager.NotifyEcsIfApplicable(new ManagedEventData
        {
            IntValue = 5,
            FloatValue = 0.0f
        }, default(EmptyContext));

        // Assert
        Assert.True(ecsHandled);
    }

    [Fact]
    public void ReactsToGameEvents()
    {
        // Arrange
        var (manager, _) = GetManager();
        var handled = false;

        manager.RegisterGameEventHandler<ManagedEventData>(ev =>
        {
            Assert.Equal(5, ev.IntValue);
            handled = true;
        });

        manager.RegisterEcsEventHandler<ManagedEventData>(ev => { Assert.Fail(); });

        // Act
        manager.InvokeInGameIfApplicable(new ManagedEventData
        {
            IntValue = 5,
            FloatValue = 0.0f
        }, default(EmptyContext));

        // Assert
        Assert.True(handled);
    }

    [Fact]
    public void ReactsToBothEvents()
    {
        // Arrange
        var (manager, _) = GetManager();
        var ecsHandled = false;
        var gameHandled = false;

        manager.RegisterEcsEventHandler<ManagedEventData>(ev =>
        {
            Assert.Equal(5, ev.IntValue);
            ecsHandled = true;
        });

        manager.RegisterGameEventHandler<ManagedEventData>(ev =>
        {
            Assert.Equal(5, ev.IntValue);
            gameHandled = true;
        });

        // Act
        manager.InvokeInGameAndNotifyEcs(new ManagedEventData
        {
            IntValue = 5,
            FloatValue = 0.0f
        }, default(EmptyContext));

        // Assert
        Assert.True(ecsHandled);
        Assert.True(gameHandled);
    }

    [Fact]
    public void ReactsToNativeEcsEvents()
    {
        // Arrange
        var (manager, _) = GetManager();
        var ecsHandled = false;

        manager.RegisterEcsEventHandler<NativeEventData>(ev =>
        {
            Assert.Equal(IntPtr.Zero, ev.Actor);
            Assert.Equal(5, ev.IntValue);
            ecsHandled = true;
        });

        manager.RegisterGameEventHandler<NativeEventData>(ev => { Assert.Fail(); });

        var ev = new NativeEventData
        {
            Actor = IntPtr.Zero,
            IntValue = 5,
        };

        var evPtr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeEventData>());
        try
        {
            Marshal.StructureToPtr(ev, evPtr, false);
            manager.NotifyEcsIfApplicable(NativeEventDataId(), evPtr);
        }
        finally
        {
            Marshal.FreeHGlobal(evPtr);
        }

        // Assert
        Assert.True(ecsHandled);
    }

    [Fact]
    public void ReactsToNativeEcsEventsAsManaged()
    {
        // Arrange
        var (manager, _) = GetManager();
        var ecsHandled = false;

        manager.RegisterEcsEventHandler<NativeEventData>(ev =>
        {
            Assert.Equal(5, ev.IntValue);
            ecsHandled = true;
        });

        manager.RegisterGameEventHandler<NativeEventData>(ev => { Assert.Fail(); });

        // Act
        manager.NotifyEcsIfApplicable(new NativeEventData
        {
            Actor = IntPtr.Zero,
            IntValue = 5,
        }, default(EmptyContext));

        // Assert
        Assert.True(ecsHandled);
    }

    /// <summary>The game reports most events on its own threads, and a handler must only ever see the ECS thread.</summary>
    [Fact]
    public void An_ecs_handler_notified_from_another_thread_runs_on_the_ecs_threads_next_update()
    {
        var (manager, ecsScheduler) = GetManager();
        Thread? ranOn = null;

        manager.RegisterEcsEventHandler<ManagedEventData>(ev =>
        {
            Assert.Equal(5, ev.IntValue);
            ranOn = Thread.CurrentThread;
        });

        var propagated = false;
        OnAnotherThread(() => propagated = manager.NotifyEcsIfApplicable(new ManagedEventData { IntValue = 5 }, default(EmptyContext)));

        Assert.True(propagated);
        Assert.Null(ranOn);

        ecsScheduler.Update();

        Assert.Same(Thread.CurrentThread, ranOn);
    }

    /// <summary>Notified on the ECS thread itself, the handler runs before the notify returns.</summary>
    [Fact]
    public void An_ecs_handler_notified_on_the_ecs_thread_runs_at_once()
    {
        var (manager, _) = GetManager();
        var handled = false;

        manager.RegisterEcsEventHandler<ManagedEventData>(_ => handled = true);
        manager.NotifyEcsIfApplicable(new ManagedEventData { IntValue = 5 }, default(EmptyContext));

        Assert.True(handled);
    }

    /// <summary>
    /// A handler that runs later still counts as the event propagating to the ECS, so invoking the same event in the
    /// game from it is refused rather than looping back.
    /// </summary>
    [Fact]
    public void A_deferred_ecs_handler_cannot_invoke_its_event_back_into_the_game()
    {
        var (manager, ecsScheduler) = GetManager();
        bool? invokedInGame = null;

        manager.RegisterGameEventHandler<ManagedEventData>(_ => Assert.Fail("The event looped back into the game."));
        manager.RegisterEcsEventHandler<ManagedEventData>(ev =>
            invokedInGame = manager.InvokeInGameIfApplicable(ev, default(EmptyContext)));

        OnAnotherThread(() => manager.NotifyEcsIfApplicable(new ManagedEventData { IntValue = 5 }, default(EmptyContext)));
        ecsScheduler.Update();

        Assert.False(invokedInGame);
    }

    /// <summary>A native event is read while the game's copy exists, and handled on the ECS thread afterwards.</summary>
    [Fact]
    public void A_native_ecs_event_is_read_at_once_and_handled_on_the_ecs_thread()
    {
        var (manager, ecsScheduler) = GetManager();
        int? handledValue = null;

        manager.RegisterEcsEventHandler<NativeEventData>(ev => handledValue = ev.IntValue);

        OnAnotherThread(() =>
        {
            var evPtr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeEventData>());
            try
            {
                Marshal.StructureToPtr(new NativeEventData { Actor = IntPtr.Zero, IntValue = 7 }, evPtr, false);
                manager.NotifyEcsIfApplicable(NativeEventDataId(), evPtr);
            }
            finally
            {
                Marshal.FreeHGlobal(evPtr);
            }
        });

        Assert.Null(handledValue);

        ecsScheduler.Update();

        Assert.Equal(7, handledValue);
    }

    /// <summary>The checks of an event that goes with an entity, each of which is asked with that entity.</summary>
    public static TheoryData<string> OwnedChecks => ["Notify", "Invoke", "MayNotify", "MayInvoke", "MayRunLocally"];

    [Theory, MemberData(nameof(OwnedChecks))]
    public void An_owned_native_event_is_decided_by_its_entity(string check)
    {
        var (ask, world, asked) = OwnedEvents(check);
        world.CreateEntity();
        var entity = world.CreateEntity();

        Assert.True(ask(entity.RawEntity));
        Assert.Equal([entity], asked);
    }

    [Theory, MemberData(nameof(OwnedChecks))]
    public void An_owned_native_event_without_an_entity_is_refused(string check)
    {
        var (ask, world, asked) = OwnedEvents(check);
        var deleted = world.CreateEntity();
        var raw = deleted.RawEntity;
        deleted.DeleteEntity();

        // An actor without an entity is reported by the game side when it raises the event, an entity that is gone is an error here
        Assert.False(ask(default));
        Assert.Empty(_log.Entries);
        Assert.False(ask(raw));
        Assert.Equal(LogLevel.Error, Assert.Single(_log.Entries).Level);

        // The same id, which another entity has by now
        Assert.Equal(raw.Id, world.CreateEntity().Id);
        Assert.False(ask(raw));
        Assert.Empty(asked);
    }

    private (Func<RawEntity, bool> Ask, EntityStore World, List<Entity> Asked) OwnedEvents(string check)
    {
        var (manager, _) = GetManager(out var container);
        var policies = container.Resolve<INativeMappingPolicyDirectory>();
        var asked = new List<Entity>();

        container.Resolve<IMappingPolicyDirectoryRegistration>().RegisterEvent<OwnedNativeEventData>(Allow, Allow, Allow);

        var id = NativeEventDataId<OwnedNativeEventData>();

        return (context => check switch
        {
            "Notify" => WithEvent(ev => manager.NotifyEcsIfApplicable(id, ev, context)),
            "Invoke" => WithEvent(ev => manager.InvokeInGameIfApplicable(id, ev, context)),
            "MayNotify" => policies.CanGameEventNotifyEcs(id, context),
            "MayInvoke" => policies.CanEcsInvokeGameEvent(id, context),
            _ => policies.CanGameEventRunLocally(id, context)
        }, container.Resolve<EntityStore>(), asked);

        bool Allow(in Entity entity)
        {
            asked.Add(entity);
            return true;
        }
    }

    private static unsafe bool WithEvent(Func<IntPtr, bool> ask)
    {
        var ev = new OwnedNativeEventData { IntValue = 7 };
        return ask((IntPtr)(&ev));
    }
}
