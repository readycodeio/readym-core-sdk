using ReadyM.Api.DI;

namespace ReadyM.Api.Tests.DI;

/// <summary>A singleton registered with a factory, which DI runs when it builds the type.</summary>
public class FactoryRegistrationTests
{
    private readonly TestContainer _container = new();

    private int _runs;

    [Fact]
    public void The_factory_runs_at_the_first_resolve_not_at_registration()
    {
        _container.RegisterSingleton(_ => Built());

        Assert.Equal(0, _runs);

        _container.Resolve<Product>();

        Assert.Equal(1, _runs);
    }

    [Fact]
    public void The_factory_gets_a_working_resolver()
    {
        _container.RegisterSingleton(new Part("wheel"));
        _container.RegisterSingleton(resolver => new Product(resolver.Resolve<Part>()));

        Assert.Equal("wheel", _container.Resolve<Product>().Part.Name);
    }

    [Fact]
    public void The_factory_runs_once()
    {
        _container.RegisterSingleton(_ => Built());

        Assert.Same(_container.Resolve<Product>(), _container.Resolve<Product>());
        Assert.Equal(1, _runs);
    }

    private Product Built()
    {
        _runs++;
        return new Product(new Part("built"));
    }

    private sealed record Part(string Name);

    private sealed record Product(Part Part);

    private sealed class TestContainer : DependencyContainerBase;
}
