using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Entities;

namespace ReadyM.SDK.Client.Systems;

/// <summary>
/// Answers <see cref="Running"/> once a tick. A game adds it to its update loop before
/// the groups holding mod systems.
/// </summary>
internal sealed class ModSystemGate(IEntities entities, ILogger logger) : BaseSystem
{
    private bool? _loggedRunning;

    /// <summary>
    /// Whether mod systems are allowed to run this frame.
    /// False when disconnected or the world entity is not present.
    /// </summary>
    public bool Running { get; private set; }

    public override string Name => nameof(ModSystemGate);

    protected internal override void OnUpdateGroup()
    {
        Running = HasWorld();
        NotifyState(Running);
    }

    private bool HasWorld()
    {
        foreach (var _ in entities.Query<World>().Entities())
            return true;

        return false;
    }

    private void NotifyState(bool running)
    {
        if (_loggedRunning == running)
            return;

        _loggedRunning = running;

        if (running)
            logger.LogInformation("Mod systems are running.");
        else
            logger.LogDebug(
                "Mod systems are held: no World entity is in the ECS. Until one is, no [Service] "
                + "update runs. A game whose ArchetypeRegistry does not take the shapes' archetype registrations leaves the "
                + "World archetype without the marker a query for it needs, and stays here forever.");
    }
}