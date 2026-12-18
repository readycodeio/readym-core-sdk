using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What a scan calls to register an assembly's declarations: each concern's generated helper, found by its well-known
/// name, run on the scan's container.
/// </summary>
public class GeneratedShapesTests
{
    private sealed class Container : DependencyContainerBase;

    private static Container Empty()
    {
        var container = new Container();
        container.Init();
        return container;
    }

    /// <summary>The archetype helper registers each extension the compilation declares, one per mixin and target.</summary>
    [Theory]
    [InlineData(typeof(Weather))]
    [InlineData(typeof(Music))]
    [InlineData(typeof(Climate))]
    public void The_archetype_helper_registers_every_extension(Type mixin)
    {
        using var container = Empty();

        Assert.True(GeneratedShapes.RegisterArchetypes(container, typeof(CoreArea).Assembly));
        Assert.Contains(container.ResolveAll<IArchetypeRegistration>(),
            registration => registration.GetType() == typeof(ExtendsArchetypeRegistration<,>).MakeGenericType(typeof(CoreArea), mixin));
    }

    [Fact]
    public void Each_helper_an_assembly_has_reports_that_it_ran()
    {
        using var container = Empty();
        var assembly = typeof(CoreArea).Assembly;

        Assert.True(GeneratedShapes.RegisterEntityHandlersFixMe(container, assembly));
        Assert.True(GeneratedShapes.RegisterServicesFixMe(container, assembly));
        Assert.True(GeneratedShapes.RegisterModConfigsFixMe(container, assembly, "missing", new FailOnErrorLogger()));
        Assert.True(GeneratedShapes.RegisterReplication(container, assembly));
    }

    /// <summary>An assembly with no declarations of its own has nothing to run.</summary>
    [Fact]
    public void An_assembly_without_declarations_reports_nothing_to_do()
    {
        using var container = Empty();
        var assembly = typeof(object).Assembly;

        Assert.False(GeneratedShapes.RegisterArchetypes(container, assembly));
        Assert.False(GeneratedShapes.RegisterEntityHandlersFixMe(container, assembly));
        Assert.False(GeneratedShapes.RegisterServicesFixMe(container, assembly));
        Assert.False(GeneratedShapes.RegisterRpcHandlersFixMe(container, assembly));
    }
}
