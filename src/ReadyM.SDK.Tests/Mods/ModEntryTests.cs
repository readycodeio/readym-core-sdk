using DryIoc;
using ReadyM.Api.DI;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Mods;

namespace ReadyM.SDK.Tests.Mods;

/// <summary>
/// What a mod is entered through: one class its loader creates with no container, whose Register adds to the
/// container in the scan and whose Init resolves out of it once the container is built.
/// </summary>
/// <remarks>
/// Created through the registry rather than through a loader, because the two loaders differ in
/// everything except this: they hand over an assembly and the mod's own folder.
/// </remarks>
public class ModEntryTests
{
    private readonly TestContainer _container = new();

    private readonly Witness _witness = new();

    public ModEntryTests()
        => _container.RegisterSingleton(_witness);

    private static ExampleEntry Create(string directory = "mods/example")
        => (ExampleEntry)ModEntryRegistry.Create(typeof(ExampleEntry).Assembly, directory)!;

    [Fact]
    public void Create_makes_the_entry_with_no_container()
        => Assert.IsType<ExampleEntry>(ModEntryRegistry.Create(typeof(ExampleEntry).Assembly, "mods/example"));

    [Fact]
    public void An_assembly_that_declares_none_creates_nothing()
        => Assert.Null(ModEntryRegistry.Create(typeof(IModEntry).Assembly, "mods/example"));

    /// <summary>Pushed in by Create, so it is the folder by the time Register or Init reads it.</summary>
    [Fact]
    public void It_is_told_which_folder_it_was_loaded_from()
        => Assert.Equal("mods/elsewhere", Create("mods/elsewhere").ModDirectory);

    [Fact]
    public void Register_adds_to_the_container_and_resolves_nothing()
    {
        IModEntry entry = Create();

        entry.Register(_container);

        Assert.True(_container.Container.IsRegistered<Dependency>());
        Assert.Equal(0, _witness.Built);
    }

    [Fact]
    public void Init_resolves_what_register_added()
    {
        var entry = Create();

        ((IModEntry)entry).Register(_container);
        ((IModEntry)entry).Init(_container);

        Assert.Same(_container.Resolve<Dependency>(), entry.Saw);
        Assert.Equal(1, _witness.Built);
    }

    [Fact]
    public void The_container_never_holds_an_entry()
    {
        IModEntry entry = Create();

        entry.Register(_container);
        entry.Init(_container);

        Assert.False(_container.Container.IsRegistered<ExampleEntry>());
        Assert.False(_container.Container.IsRegistered<IModEntry>());
    }

    private sealed class TestContainer : DependencyContainerBase;
}

public sealed class Witness
{
    public int Built { get; set; }
}

public sealed class Dependency
{
    public Dependency(Witness witness) => witness.Built++;
}

[ModEntry]
public sealed partial class ExampleEntry
{
    public Dependency? Saw { get; private set; }

    private void Register(IDependencyRegistrar services) => services.RegisterSingleton<Dependency>();

    private void Init(IDependencyResolver services) => Saw = services.Resolve<Dependency>();
}
