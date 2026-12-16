using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Components;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Archetypes;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;

namespace ReadyM.Relay.Server.Sdk.Ecs.Components;

internal sealed class ModArchetypeRegistry : IArchetypeRegistry, IHostedService
{
    private readonly ILogger _logger;

    private readonly RegisterArchetypeDelegate _registerArchetypeDelegate;
    private readonly ModifyArchetypeDelegate _modifyArchetypeDelegate;

    private readonly Dictionary<ArchetypeId, ArchetypeEntry> _archetypeEntries = [];
    private readonly CollectComponentIdsCallback _componentIdCallback;
    private readonly ComponentInitCallback _componentInitCallback;
    private readonly List<IArchetypeBuilderCallback> _filters = [];

    private readonly IEnumerable<IArchetypeRegistration> _registrations;

    public ModArchetypeRegistry(ArchetypePointers pointers, IEnumerable<IArchetypeRegistration> registrations, ModAllComponentRegistry components, EcsApi ecs, ILogger logger)
    {
        _logger = logger;
        _componentIdCallback = new CollectComponentIdsCallback(components, _logger);
        _componentInitCallback = new ComponentInitCallback(ecs);
        _registrations = registrations;

        _registerArchetypeDelegate = Marshal.GetDelegateForFunctionPointer<RegisterArchetypeDelegate>(pointers.RegisterArchetype);
        _modifyArchetypeDelegate = Marshal.GetDelegateForFunctionPointer<ModifyArchetypeDelegate>(pointers.ModifyArchetype);
    }

    public void OnScopeStart()
    {
        foreach (var registration in _registrations)
        {
            registration.Register(this);
        }
    }

    private struct ArchetypeEntry
    {
        public ArchetypeBuilder Builder;
        public List<int> ComponentIds;
        public Action<int>? PostCreateInit;
    }

    private sealed class CollectComponentIdsCallback(ModAllComponentRegistry components, ILogger logger) : IArchetypeBuilderCallback
    {
        public List<int>? ComponentIds;

        public void AcceptComponentType<T>(ArchetypeBuilder builder)
            where T : struct, IComponent
        {
            var componentId = components.GetComponentId<T>();
            if (!ComponentIds!.Contains(componentId))
                ComponentIds.Add(componentId);
        }

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue) where T : struct, IComponent
            => AcceptComponentType<T>(builder);

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
            => throw new NotSupportedException("Adding components by struct index is not supported in the mod archetype registry.");

        // A tag is not a component and takes no id, so there is nothing to collect. The host puts a
        // mod's tags on the archetype itself, see ServerEntityApi.
        public void AcceptTag<T>(ArchetypeBuilder builder)
            where T : struct, ITag
        {
            // empty
        }

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
        {
            // empty
        }
    }

    private class ComponentInitCallback(EcsApi ecs) : IArchetypeBuilderCallback
    {
        public Action<int>? PostCreateInit;

        public void AcceptComponentType<T>(ArchetypeBuilder builder)
            where T : struct, IComponent
        {
            if (!typeof(INativeInit).IsAssignableFrom(typeof(T)))
            {
                return;
            }

            // Dispatched through the interface rather than a reflected delegate. Nothing calls Init
            // directly, so under PublishAot the reflection lookup found no method and native init was
            // skipped with only a warning, leaving NativeList fields unallocated. An interface call is
            // a static reference, so every implementation stays rooted with no trimming descriptor to
            // maintain.
            if (default(T) is not INativeInit)
            {
                throw new InvalidOperationException(
                    $"Component {typeof(T)} implements {nameof(INativeInit)} but cannot be dispatched to it, "
                    + "so its native fields would never be allocated.");
            }

            PostCreateInit = (Action<int>?)Delegate.Combine(PostCreateInit, new Action<int>(entityId =>
            {
                ref var comp = ref ecs.GetComponentRef<T>(entityId);

                // Boxed, so Init mutates the box, then copied back into the store.
                var init = (INativeInit)comp;
                init.Init(AllocatorKind.Default);
                comp = (T)init;
            }));
        }

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue)
            where T : struct, IComponent
        {
            // Before the native init, which allocates into the struct and would be overwritten by this assignment.
            PostCreateInit = (Action<int>?)Delegate.Combine(PostCreateInit, new Action<int>(entityId =>
            {
                ecs.GetComponentRef<T>(entityId) = defaultValue;
            }));

            AcceptComponentType<T>(builder);
        }

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
        {
            // empty
        }

        public void AcceptTag<T>(ArchetypeBuilder builder)
            where T : struct, ITag
        {
            // empty
        }

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
        {
            // empty
        }
    }

    /// <summary>
    /// Collects the default-value and native-init handlers for everything currently on the builder. Accept replays
    /// the builder's components once, so the callback has to be reset around it or handlers leak into the next
    /// archetype.
    /// </summary>
    private Action<int>? CreatePostCreateInit(ArchetypeBuilder builder)
    {
        try
        {
            _componentInitCallback.PostCreateInit = null;
            builder.Accept(_componentInitCallback);
            return _componentInitCallback.PostCreateInit;
        }
        finally
        {
            _componentInitCallback.PostCreateInit = null;
        }
    }

    /// <summary>Every component id currently on the builder.</summary>
    private List<int> GetComponentIds(ArchetypeBuilder builder)
    {
        var componentIds = new List<int>();
        _componentIdCallback.ComponentIds = componentIds;
        builder.Accept(_componentIdCallback);
        _componentIdCallback.ComponentIds = null;

        return componentIds;
    }

    /// <summary>
    /// The component ids on the builder that the host has not been told about yet. Derived by
    /// comparing against what was already sent, because the builder always reports its whole set.
    /// </summary>
    private List<int> GetUnsentComponentIds(ArchetypeEntry entry)
    {
        var unsent = new List<int>();
        foreach (var id in GetComponentIds(entry.Builder))
        {
            if (!entry.ComponentIds.Contains(id) && !unsent.Contains(id))
            {
                unsent.Add(id);
            }
        }

        return unsent;
    }

    private NativeList<int> ToNative(List<int> lst)
    {
        var componentList = new NativeList<int>(lst.Count, AllocatorKind.Default);
        foreach (var id in lst)
        {
            componentList.Add(id);
        }

        return componentList;
    }

    public void RegisterArchetype(ArchetypeName name, ArchetypeBuilder builder)
    {
        if (string.IsNullOrEmpty(name.Value))
            throw new ArgumentException("An archetype name must not be empty.", nameof(name));

        // FixMe(2026-10-18-twins-archetypes): a mod's archetype crosses to the host after Store sealed and takes the
        // next id there. It becomes a registration Store receives before it seals.
        {
            // Throws when the UTF-8 encoded name does not fit.
            RegisterArchetypeLateFixMe(new NativeString256(name.Value, false), builder);
        }
    }

    // FixMe(2026-10-18-twins-archetypes): registers on the host through a pointer, after Store sealed, and keeps the
    // id the host handed back. Mod archetypes become registrations Store receives before it seals.
    private ArchetypeId RegisterArchetypeLateFixMe(NativeString256 name, ArchetypeBuilder builder)
    {
        foreach (var filter in _filters)
        {
            builder.RegisterFilter(filter);
        }

        var componentList = GetComponentIds(builder);
        var nativeComponentList = ToNative(componentList);
        var archetypeId = _registerArchetypeDelegate(name, nativeComponentList);

        _archetypeEntries[archetypeId] = new ArchetypeEntry
        {
            Builder = builder,
            ComponentIds = componentList,
            PostCreateInit = CreatePostCreateInit(builder),
        };

        _logger.LogDebug("Registering archetype {Archetype} '{Name}' {Components}", archetypeId, name.ToString(), componentList);

        return archetypeId;
    }

    // FixMe(2026-10-18-twins-archetypes): a mod cannot modify an archetype by name yet, since its registrations run
    // after Store sealed. It records the modification for Store's seal, like Store.ModifyArchetype.
    public void ModifyArchetype(ArchetypeName name, Action<ArchetypeBuilder> callback)
        => throw new NotSupportedException(
            $"A mod cannot modify the archetype '{name}' yet: its registrations run after the host's archetypes sealed.");
    
    /// <summary>
    /// Runs for an entity of an archetype no mod registered, which is where a mod's components
    /// sit when it extended one of the game's own archetypes.
    /// </summary>
    internal Action<RawEntity, bool>? ExtensionInit { get; set; }

    public void RunPostCreateInit(ArchetypeId archetypeId, RawEntity entity, byte local)
    {
        try
        {
            // An archetype a mod registered is one a mod creates entities of, and that path has
            // already run everything the shape asked for. This is the other kind.
            if (_archetypeEntries.TryGetValue(archetypeId, out var entry))
                entry.PostCreateInit?.Invoke(entity.Id);
            else
                ExtensionInit?.Invoke(entity, local != 0);
        }
        catch (Exception e)
        {
            // Throwing here would propagate across the interop border out of the host's entity creation.
            _logger.LogError(e, "Native init failed for entity {EntityId} of archetype {Archetype}", entity.Id, archetypeId);
        }
    }
    
    public void RegisterFilter(IArchetypeBuilderCallback filter)
    {
        _filters.Add(filter);

        // FixMe(2026-10-18-twins-archetypes): a filter added after a mod's archetypes registered changes them on the
        // host after Store sealed. Filters reach Store before it seals, with the mods' registrations.
        foreach (var archetypeId in _archetypeEntries.Keys.ToList())
        {
            var entry = _archetypeEntries[archetypeId];
            entry.Builder.RegisterFilter(filter);

            var added = GetUnsentComponentIds(entry);
            if (added.Count == 0)
            {
                continue;
            }

            entry.ComponentIds.AddRange(added);
            entry.PostCreateInit = CreatePostCreateInit(entry.Builder);
            _archetypeEntries[archetypeId] = entry;

            _logger.LogDebug("Filter added {Components} to already registered archetype {Archetype}",
                added, archetypeId);

            _modifyArchetypeDelegate(archetypeId, ToNative(added));
        }
    }

    public void Dispose()
    {
        // do nothing
    }
}