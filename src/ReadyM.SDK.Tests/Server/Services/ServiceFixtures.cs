using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.SDK.Server.Seeding;
using ReadyM.SDK.Services;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Server.Services;

/// <summary>What the fixtures below did, in order, for one test's container.</summary>
internal sealed class Journal
{
    public List<string> Entries { get; } = [];
}

/// <summary>A service written the way the generator completes one, so no [Service] lands in the SDK's statics.</summary>
internal abstract class JournaledService : IService
{
    protected JournaledService(Journal journal)
    {
        Journal = journal;
        Journal.Entries.Add($"built {GetType().Name}");
    }

    protected Journal Journal { get; }

    public ServiceSwitch Switch { get; } = new();

    public virtual void Switched(bool enabled) => Journal.Entries.Add($"{(enabled ? "enabled" : "disabled")} {GetType().Name}");
}

/// <summary>Enables Quiet when it is enabled, and Kiln when it is disabled.</summary>
internal sealed class Chain(Journal journal, IServices services) : JournaledService(journal)
{
    public override void Switched(bool enabled)
    {
        base.Switched(enabled);

        if (enabled)
            services.Enable<Quiet>();
        else
            services.Enable<Kiln>();
    }
}

/// <summary>Disables Anvil when it is enabled.</summary>
internal sealed class Lever(Journal journal, IServices services) : JournaledService(journal)
{
    public override void Switched(bool enabled)
    {
        base.Switched(enabled);

        if (enabled)
            services.Disable<Anvil>();
    }
}

internal sealed class Kiln(Journal journal) : JournaledService(journal), IStartedService, IStoppedService
{
    public void Start() => Journal.Entries.Add("started Kiln");

    public void Stop() => Journal.Entries.Add("stopped Kiln");
}

internal sealed class Anvil(Journal journal) : JournaledService(journal), IStartedService, IStoppedService
{
    public void Start() => Journal.Entries.Add("started Anvil");

    public void Stop() => Journal.Entries.Add("stopped Anvil");
}

/// <summary>Has a Stop and no Start, and throws from it.</summary>
internal sealed class Bucket(Journal journal) : JournaledService(journal), IStoppedService
{
    public void Stop()
    {
        Journal.Entries.Add("stopped Bucket");
        throw new InvalidOperationException("the bucket leaks");
    }
}

internal sealed class Quiet(Journal journal) : JournaledService(journal);

internal sealed class Bellows(Journal journal) : JournaledService(journal), IUpdatingService
{
    public void Update(in UpdateTime time) => Journal.Entries.Add("updated Bellows");
}

internal sealed class Forge(Journal journal) : JournaledService(journal), IUpdatingService
{
    public void Update(in UpdateTime time) => Journal.Entries.Add("updated Forge");
}

internal sealed class Hammer(Journal journal) : JournaledService(journal), IUpdatingService
{
    public void Update(in UpdateTime time) => Journal.Entries.Add("updated Hammer");
}

/// <summary>A seeder of two kinds, so one instance is handed over under both.</summary>
internal sealed class Orchard(Journal journal) : JournaledService(journal), IAreaSeeder, ICellSeeder
{
    public void Seed(Area area) => Journal.Entries.Add($"seeded area {GetType().Name}");

    public void Seed(Cell cell) => Journal.Entries.Add($"seeded cell {GetType().Name}");
}

internal sealed class Meadow(Journal journal) : JournaledService(journal), ICellSeeder
{
    public void Seed(Cell cell) => Journal.Entries.Add($"seeded cell {GetType().Name}");
}

internal sealed class Quarry(Journal journal) : JournaledService(journal), IWorldSeeder
{
    public void Seed(World world) => Journal.Entries.Add($"seeded world {GetType().Name}");
}

/// <summary>Keeps what was warned about.</summary>
internal sealed class Warnings : ILogger
{
    public List<string> Logged { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Warning)
            Logged.Add(formatter(state, exception));
    }
}

/// <summary>A container as the managed mod side builds one: the journal and the logger, nothing else yet.</summary>
internal sealed class ServiceContainer : DependencyContainerBase
{
    public ServiceContainer(Journal journal, ILogger? logger = null)
    {
        Init();
        RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        RegisterSingleton(journal);
        RegisterSingleton(logger ?? new Warnings());
    }

    public IDependencyContainer Services => this;
}
