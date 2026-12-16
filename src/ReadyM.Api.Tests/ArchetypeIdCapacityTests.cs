using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using Xunit;

namespace ReadyM.Api.Tests;

/// <summary>An archetype's id is one byte, so a world holds 256 of them.</summary>
public sealed class ArchetypeIdCapacityTests
{
    private struct PlainComponent : IComponent
    {
        public int Value;
    }

    private sealed class Registration(Action<IArchetypeRegistry> configure) : IArchetypeRegistration
    {
        public void Register(IArchetypeRegistry registry) => configure(registry);
    }

    /// <summary>The counter used to wrap round to 0, handing a second archetype the first one's id.</summary>
    [Fact]
    public void The_archetype_after_the_last_id_is_refused_rather_than_given_a_used_one()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => new ArchetypeRegistry(new EntityStore(), NullLogger.Instance, [
            new Registration(registry =>
            {
                for (var i = 0; i < 257; i++)
                    registry.RegisterArchetype(new ArchetypeName($"Archetype{i}"), new ArchetypeBuilder().Add<PlainComponent>());
            }),
        ], []));

        Assert.Contains("256", refused.Message);
    }
}
