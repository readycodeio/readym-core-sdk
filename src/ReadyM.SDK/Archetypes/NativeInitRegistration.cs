using ReadyM.Api.ECS.Components;
using ReadyM.Native.LowLevel;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Archetypes;

/// <summary>One component holding a native collection, which has to be given its memory before anything reads it.</summary>
internal abstract class NativeInitRegistration
{
    public abstract Type Component { get; }

    public abstract void Init(in EntityHandle handle);

    public abstract void InitIfPresent(int entityId, IComponentsById components);
}

/// <summary>The init of <typeparamref name="TComponent"/>, which reaches the component by reference so it writes into the store.</summary>
internal sealed class NativeInitRegistration<TComponent> : NativeInitRegistration
    where TComponent : struct, Friflo.Engine.ECS.IComponent, INativeInit
{
    public override Type Component => typeof(TComponent);

    public override void Init(in EntityHandle handle)
        => handle.GetComponent<TComponent>().Init(AllocatorKind.Default);

    public override void InitIfPresent(int entityId, IComponentsById components)
    {
        if (components.Has<TComponent>(entityId))
            components.Ref<TComponent>(entityId).Init(AllocatorKind.Default);
    }
}
