using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Server.Seeding;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Server.Services;

public class ModSeederRegistryTests
{
    private static readonly RawEntity Scope = RawEntities.FromId(1);

    private static ModSeederRegistry Registry(
        IEnumerable<IWorldSeeder>? world = null,
        IEnumerable<IDimensionSeeder>? dimensions = null,
        IEnumerable<IAreaSeeder>? areas = null,
        IEnumerable<ICellSeeder>? cells = null,
        ILogger? logger = null)
        => new(world ?? [], dimensions ?? [], areas ?? [], cells ?? [], null!, new StubNetworkTime(), new StubChangeTracking(),
            logger ?? new Warnings());

    [Fact]
    public void Each_Seed_member_runs_its_kinds_seeders_in_registration_order()
    {
        var journal = new Journal();
        var orchard = new Orchard(journal);
        var meadow = new Meadow(journal);
        var lodge = new Lodge(journal);

        using var registry = Registry(world: [new Quarry(journal)], dimensions: [lodge], areas: [orchard], cells: [meadow, orchard]);
        journal.Entries.Clear();

        registry.SeedWorld(Scope);
        registry.SeedDimension(DimensionId.Shared, Scope);
        registry.SeedArea(new AreaId("area"), Scope);
        registry.SeedCell(default, Scope);

        Assert.Equal(["seeded world Quarry", "seeded dimension Lodge", "seeded area Orchard", "seeded cell Meadow", "seeded cell Orchard"],
            journal.Entries);
    }

    [Fact]
    public void A_seeder_that_throws_is_logged_and_the_next_one_runs()
    {
        var journal = new Journal();
        var errors = new Errors();

        using var registry = Registry(cells: [new Rockfall(), new Meadow(journal)], logger: errors);
        journal.Entries.Clear();

        registry.SeedCell(default, Scope);

        Assert.Equal(["seeded cell Meadow"], journal.Entries);
        Assert.StartsWith($"Cell seeder {typeof(Rockfall).FullName}.Seed of mod 'ReadyM.SDK.Tests' threw", Assert.Single(errors.Logged));
    }

    [Fact]
    public void No_seeders_of_a_kind_runs_nothing()
    {
        var journal = new Journal();

        using var registry = Registry(world: [new Quarry(journal)]);
        journal.Entries.Clear();

        registry.SeedCell(default, Scope);

        Assert.Empty(journal.Entries);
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
        registry.SeedArea(new AreaId("area"), Scope);
        registry.SeedCell(default, Scope);

        Assert.Equal(["built Orchard", "seeded area Orchard", "seeded cell Orchard"], journal.Entries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Seeders_run_in_the_order_they_were_registered(bool meadowFirst)
    {
        var journal = new Journal();
        using var container = new ServiceContainer(journal);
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
        journal.Entries.Clear();

        registry.SeedCell(default, Scope);

        var expected = meadowFirst
            ? new[] { "seeded cell Meadow", "seeded cell Orchard" }
            : ["seeded cell Orchard", "seeded cell Meadow"];

        Assert.Equal(expected, journal.Entries);
    }

    private static void RegisterCellSeeder<T>(ReadyM.Api.DI.IDependencyContainer services) where T : class, IService, ICellSeeder
    {
        ServiceRegistrationHelper.Register<T>(services);
        ServiceRegistrationHelper.RegisterAs<T, ICellSeeder>(services);
    }

    private sealed class Lodge(Journal journal) : IDimensionSeeder
    {
        public void Seed(Dimension dimension) => journal.Entries.Add($"seeded dimension {GetType().Name}");
    }

    private sealed class Rockfall : ICellSeeder
    {
        public void Seed(Cell cell) => throw new InvalidOperationException("The rocks fell.");
    }

    private sealed class StubNetworkTime : INetworkTime
    {
        public uint GetCurrentTime() => 0;
    }

    private sealed class Errors : ILogger
    {
        public List<string> Logged { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                Logged.Add(formatter(state, exception));
        }
    }
}
