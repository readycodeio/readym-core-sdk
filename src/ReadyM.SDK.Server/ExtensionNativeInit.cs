using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server;

/// <summary>What the SDK initializes on every entity the AOT side creates.</summary>
// FixMe(2026-10-19-twins-scan-sdk): static, over NativeInitRegistry's static table. ExtensionNativeInit becomes an
// instance over its container's entity handler registry.
internal static class ExtensionNativeInit
{
    private static IEntityApi? _api;

    public static void Use(IEntityApi api) => _api = api;

    /// <summary>Called for every entity the AOT side creates: native init, then create handlers when local.</summary>
    /// <param name="local">False for an entity that was created elsewhere and was replicated here.</param>
    public static void Run(RawEntity entity, IComponentsById components, bool local)
    {
        NativeInitRegistry.InitIfPresentFixMe(entity.Id, components);

        // Do not run create handlers for entities that were created elsewhere and were replicated here.
        if (!local || !CreateHandlerRegistry.Any || _api is null)
            return;

        CreateHandlerRegistry.RunAll(new EntityHandle(entity, _api));
    }
}