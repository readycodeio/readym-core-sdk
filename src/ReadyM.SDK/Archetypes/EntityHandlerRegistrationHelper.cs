using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Components;

namespace ReadyM.SDK.Archetypes;

/// <summary>Puts the native init registration generated code cannot name in the container; stateless.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class EntityHandlerRegistrationHelper
{
    /// <summary>The init of a shape's component that holds a native collection.</summary>
    public static void RegisterNativeInit<TComponent>(IDependencyContainer services)
        where TComponent : struct, Friflo.Engine.ECS.IComponent, INativeInit
        => services.RegisterSingleton<NativeInitRegistration, NativeInitRegistration<TComponent>>();
}
