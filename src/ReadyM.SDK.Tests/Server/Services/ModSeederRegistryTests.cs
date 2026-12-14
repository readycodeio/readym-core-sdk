using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Server.Seeding;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Server.Services;

/// <summary>
/// The mods' seeders as the server receives them: in registration order, World first, then Dimension, Area, Cell. The
/// entity API, the clock and the change store are never reached here, since nothing is seeded.
/// </summary>
public class ModSeederRegistryTests
{
    private static ModSeederRegistry Registry(
        IEnumerable<IWorldSeeder>? world = null,
        IEnumerable<IAreaSeeder>? areas = null,
        IEnumerable<ICellSeeder>? cells = null)
        => new(world ?? [], [], areas ?? [], cells ?? [], null!, null!, null!, new Warnings());

    private static unsafe List<(SeederKind Kind, string Seeder)> Descriptors(ModSeederRegistry registry)
        => new ReadOnlySpan<SeederDescriptor>((void*)registry.DescriptorsFixMe, registry.Count)
            .ToArray()
            .Select(descriptor => (descriptor.Kind, descriptor.Seeder.ToString()))
            .ToList();

    [Fact]
    public void Seeders_keep_the_order_they_were_given_World_first_then_Dimension_Area_Cell()
    {
        var journal = new Journal();
        var orchard = new Orchard(journal);
        var meadow = new Meadow(journal);

        using var registry = Registry(world: [new Quarry(journal)], areas: [orchard], cells: [meadow, orchard]);

        Assert.Equal(4, registry.Count);
        Assert.Equal(
            [
                (SeederKind.World, typeof(Quarry).FullName!),
                (SeederKind.Area, typeof(Orchard).FullName!),
                (SeederKind.Cell, typeof(Meadow).FullName!),
                (SeederKind.Cell, typeof(Orchard).FullName!),
            ],
            Descriptors(registry));
    }

    [Fact]
    public void No_seeders_no_descriptors()
    {
        using var registry = Registry();

        Assert.Equal(0, registry.Count);
        Assert.Equal(IntPtr.Zero, registry.DescriptorsFixMe);
    }

    [Fact]
    public void Dispose_frees_the_descriptors_once()
    {
        var registry = Registry(world: [new Quarry(new Journal())]);
        Assert.NotEqual(IntPtr.Zero, registry.DescriptorsFixMe);

        registry.Dispose();
        Assert.Equal(IntPtr.Zero, registry.DescriptorsFixMe);

        registry.Dispose();
        Assert.Equal(IntPtr.Zero, registry.DescriptorsFixMe);
    }

    [Fact]
    public void Declaring_builds_nothing_and_a_seeder_of_two_kinds_is_handed_over_as_one_instance()
    {
        var journal = new Journal();
        using var container = new ServiceContainer(journal);
        var services = container.Services;

        ServiceRegistrationHelper.Register<Orchard>(services);
        ServiceRegistrationHelper.RegisterAs<Orchard, IAreaSeeder>(services);
        ServiceRegistrationHelper.RegisterAs<Orchard, ICellSeeder>(services);

        Assert.Empty(journal.Entries);

        using var registry = Registry(areas: services.ResolveAll<IAreaSeeder>(), cells: services.ResolveAll<ICellSeeder>());

        Assert.Equal(["built Orchard"], journal.Entries);
        Assert.Equal([SeederKind.Area, SeederKind.Cell], Descriptors(registry).Select(descriptor => descriptor.Kind));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Seeders_come_out_in_the_order_they_were_registered(bool meadowFirst)
    {
        using var container = new ServiceContainer(new Journal());
        var services = container.Services;

        if (meadowFirst)
        {
            RegisterCellSeeder<Meadow>(services);
            RegisterCellSeeder<Orchard>(services);
        }
        else
        {
            RegisterCellSeeder<Orchard>(services);
            RegisterCellSeeder<Meadow>(services);
        }

        using var registry = Registry(cells: services.ResolveAll<ICellSeeder>());

        var expected = meadowFirst
            ? new[] { typeof(Meadow).FullName!, typeof(Orchard).FullName! }
            : [typeof(Orchard).FullName!, typeof(Meadow).FullName!];

        Assert.Equal(expected, Descriptors(registry).Select(descriptor => descriptor.Seeder));
    }

    private static void RegisterCellSeeder<T>(ReadyM.Api.DI.IDependencyContainer services) where T : class, IService, ICellSeeder
    {
        ServiceRegistrationHelper.Register<T>(services);
        ServiceRegistrationHelper.RegisterAs<T, ICellSeeder>(services);
    }
}
