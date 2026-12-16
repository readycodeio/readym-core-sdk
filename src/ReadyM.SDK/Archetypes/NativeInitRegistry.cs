using System.Collections.Concurrent;
using System.ComponentModel;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Components;
using ReadyM.SDK.Entities;
using ReadyM.Native.LowLevel;

namespace ReadyM.SDK.Archetypes;

/// <summary>Which components have to be given their memory before anything reads them.</summary>
/// <remarks>
/// A native collection is a handle to memory nobody has taken yet, so a component holding one is
/// unusable until it has been created. Creating an entity runs this for every component it carries,
/// which is why a mod never has to remember to.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class NativeInitRegistry
{
    private static readonly ConcurrentDictionary<Type, Initializer> Initializers = new();

    /// <summary>Called by generated code for a component holding a native collection.</summary>
    public static void Register<TComponent>()
        where TComponent : struct, Friflo.Engine.ECS.IComponent, INativeInit
        => Initializers[typeof(TComponent)] = new Initializer<TComponent>();

    /// <summary>
    /// Nothing to do for the common shape, which holds no collection at all, so the lookup is
    /// skipped outright rather than once per component.
    /// </summary>
    internal static bool Any => !Initializers.IsEmpty;

    /// <summary>Runs every initializer's init on the entity, for each component it carries.</summary>
    // FixMe(2026-10-19-twins-scan-sdk): reads the static Initializers table. EntityHandlerRegistry.InitNativeIfPresent
    // replaces it, over the inits the scan registered.
    internal static void InitIfPresentFixMe(int entityId, IComponentsById components)
    {
        foreach (var initializer in Initializers.Values)
            initializer.InitIfPresent(entityId, components);
    }

    internal static void InitAll(in EntityHandle handle, ComponentSet components)
    {
        foreach (var component in components.Types)
            if (Initializers.TryGetValue(component, out var initializer))
                initializer.Init(handle);
    }

    // The component type is only known where the shape was generated, so it is captured here. The
    // call reaches the component by reference, so Init writes into the store rather than a copy.
    private abstract class Initializer
    {
        internal abstract void Init(in EntityHandle handle);

        internal abstract void InitIfPresent(int entityId, IComponentsById components);
    }

    private sealed class Initializer<T> : Initializer
        where T : struct, Friflo.Engine.ECS.IComponent, INativeInit
    {
        internal override void Init(in EntityHandle handle)
            => handle.GetComponent<T>().Init(AllocatorKind.Default);

        internal override void InitIfPresent(int entityId, IComponentsById components)
        {
            if (components.Has<T>(entityId))
                components.Ref<T>(entityId).Init(AllocatorKind.Default);
        }
    }
}
