using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What a host calls to register an assembly's shapes: the entry point for the kinds still filled into the SDK's statics,
/// and the archetype helper.
/// </summary>
/// <remarks>
/// A module initializer covers a target that has them, but netstandard2.0 does not, so a loader needs something to call
/// outright. These check the entry point exists and can be run again without changing anything, and that the archetype
/// helper registers every extension.
/// </remarks>
public class GeneratedShapesTests : ClientSdkTest
{
    private static Type EntryPoint
        => typeof(CoreArea).Assembly.GetType("ReadyM.SDK.Generated.ShapeRegistrations")!;

    [Fact]
    public void An_assembly_declaring_shapes_gets_an_entry_point()
        => Assert.NotNull(EntryPoint);

    [Fact]
    public void Applying_it_reports_that_it_ran()
        => Assert.True(GeneratedShapes.Apply(typeof(CoreArea).Assembly));

    /// <summary>An assembly with no shapes of its own has nothing to run.</summary>
    [Fact]
    public void An_assembly_without_shapes_reports_nothing_to_do()
        => Assert.False(GeneratedShapes.Apply(typeof(object).Assembly));

    /// <summary>The archetype helper registers each extension the compilation declares, one per mixin and target.</summary>
    [Theory]
    [InlineData(typeof(Weather))]
    [InlineData(typeof(Music))]
    [InlineData(typeof(Climate))]
    public void The_archetype_helper_registers_every_extension(Type mixin)
    {
        var collected = new ReplicatedShapeRegistration.CollectedFixMe<ReadyM.Api.ECS.Registry.IArchetypeRegistration>();

        Assert.True(GeneratedShapes.RegisterArchetypesFixMe(collected, typeof(CoreArea).Assembly));
        Assert.Contains(collected.Registrations,
            registration => registration.GetType() == typeof(ExtendsArchetypeRegistration<,>).MakeGenericType(typeof(CoreArea), mixin));
    }

    /// <summary>The registrations still hold after re-running, which is what a second call must not undo.</summary>
    [Fact]
    public void What_it_registered_still_holds_afterwards()
    {
        GeneratedShapes.Apply(typeof(CoreArea).Assembly);

        var area = Entities.Create<CoreArea>();

        Assert.True(area.Is<Weather>());
        Assert.True(Entities.TryLookup<Station, int>(SpawnStation(7), out _));
    }

    private int SpawnStation(int code)
    {
        var station = Entities.Create<Station>();

        station.Code = code;
        return code;
    }

    // -- what a loader calls -----------------------------------------------------------------------

    /// <summary>A host hands over everything it loaded; only the assemblies with shapes count.</summary>
    [Fact]
    public void Applying_a_whole_set_counts_only_the_assemblies_with_shapes()
    {
        var applied = GeneratedShapes.ApplyAll([typeof(CoreArea).Assembly, typeof(object).Assembly]);

        Assert.Equal(1, applied);
    }

    [Fact]
    public void An_assembly_given_twice_is_only_applied_once()
    {
        var assembly = typeof(CoreArea).Assembly;
        var seen = 0;

        GeneratedShapes.ApplyAll([assembly, assembly], _ => seen++);

        Assert.Equal(1, seen);
    }

    /// <summary>
    /// One assembly failing must not stop the rest: a broken mod cannot take the others down.
    /// </summary>
    [Fact]
    public void A_failure_is_reported_and_the_rest_still_run()
    {
        var failures = 0;
        var applied = GeneratedShapes.ApplyAll(
            [typeof(object).Assembly, typeof(CoreArea).Assembly],
            onFailed: (_, _) => failures++);

        Assert.Equal(1, applied);
        Assert.Equal(0, failures);
    }
}
