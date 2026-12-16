using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Client.Archetypes;

/// <summary>
/// The mods' shapes' archetypes on a game client's ArchetypeRegistry: each shape's declaration and each [Extends].
/// </summary>
// FixMe(2026-10-19-twins-scan-sdk): the client reaches the generated archetype registrations by walking this SDK copy's
// load context. The client's own scan registers them in its container, and ArchetypeRegistry takes them there.
// FixMe(2026-10-19-twins-scan-sdk): resolving ArchetypeRegistry (so ClientEntityApi) before the mods load misses their
// shapes, and the client has no phase to tell. The client's own scan and phases make it a startup error.
internal sealed class ShapeArchetypeRegistrationFixMe : IArchetypeRegistration
{
    private readonly List<IArchetypeRegistration> _registrations;

    // FixMe(2026-10-19-twins-scan-sdk): collects the registrations by walking this SDK copy's load context. The client's
    // own scan registers them in its container.
    public ShapeArchetypeRegistrationFixMe()
    {
        var collected = new ReplicatedShapeRegistration.CollectedFixMe<IArchetypeRegistration>();

        foreach (var assembly in ReplicatedShapeRegistration.OwnAssemblies())
            GeneratedShapes.RegisterArchetypesFixMe(collected, assembly);

        _registrations = collected.Registrations;
    }

    public void Register(IArchetypeRegistry registry)
    {
        foreach (var registration in _registrations)
            registration.Register(registry);
    }
}
