using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Seeding;

/// <summary>
/// The mods' seeders, run kind by kind in registration order, on the game thread inside the scope's creation. DI hands
/// each interface's seeders over in registration order, which is the mods' load order and, within one assembly, the
/// ordinal order of the services' full names.
/// </summary>
internal sealed class ModSeederRegistry : IDisposable
{
    public struct NativeBinding
    {
        public required IntPtr SeedWorld;       // SeedWorldDelegate
        public required IntPtr SeedDimension;   // SeedDimensionDelegate
        public required IntPtr SeedArea;        // SeedAreaDelegate
        public required IntPtr SeedCell;        // SeedCellDelegate
    }

    private readonly IEntityApi _api;
    private readonly INetworkTime _netTime;
    private readonly IChangeTrackingStore _changes;
    private readonly ILogger _logger;
    private readonly IWorldSeeder[] _worldSeeders;
    private readonly IDimensionSeeder[] _dimensionSeeders;
    private readonly IAreaSeeder[] _areaSeeders;
    private readonly ICellSeeder[] _cellSeeders;

    private readonly PinnedDelegateStore _pinnedDelegates;

    public ModSeederRegistry(
        IEnumerable<IWorldSeeder> worldSeeders,
        IEnumerable<IDimensionSeeder> dimensionSeeders,
        IEnumerable<IAreaSeeder> areaSeeders,
        IEnumerable<ICellSeeder> cellSeeders,
        IEntityApi api,
        INetworkTime netTime,
        IChangeTrackingStore changes,
        ILogger logger)
    {
        _api = api;
        _netTime = netTime;
        _changes = changes;
        _logger = logger;
        _pinnedDelegates = new PinnedDelegateStore(logger);

        _worldSeeders = [.. worldSeeders];
        _dimensionSeeders = [.. dimensionSeeders];
        _areaSeeders = [.. areaSeeders];
        _cellSeeders = [.. cellSeeders];

        LogSeeders(SeederKind.World, _worldSeeders);
        LogSeeders(SeederKind.Dimension, _dimensionSeeders);
        LogSeeders(SeederKind.Area, _areaSeeders);
        LogSeeders(SeederKind.Cell, _cellSeeders);
    }

    public NativeBinding CreateNativeBinding() => new()
    {
        SeedWorld = _pinnedDelegates.PinDelegate<SeedWorldDelegate>(SeedWorld),
        SeedDimension = _pinnedDelegates.PinDelegate<SeedDimensionDelegate>(SeedDimension),
        SeedArea = _pinnedDelegates.PinDelegate<SeedAreaDelegate>(SeedArea),
        SeedCell = _pinnedDelegates.PinDelegate<SeedCellDelegate>(SeedCell),
    };

    public void SeedWorld(RawEntity world)
        => Run(SeederKind.World, _worldSeeders, world, static (seeder, handle) => seeder.Seed(Shape<World>(handle)),
            name => _logger.LogDebug("World seeder {Seeder} ran", name));

    public void SeedDimension(DimensionId dimension, RawEntity scope)
        => Run(SeederKind.Dimension, _dimensionSeeders, scope, static (seeder, handle) => seeder.Seed(Shape<Dimension>(handle)),
            name => _logger.LogDebug("Dimension seeder {Seeder} ran for {Dimension}", name, dimension));

    public void SeedArea(AreaId area, RawEntity scope)
        => Run(SeederKind.Area, _areaSeeders, scope, static (seeder, handle) => seeder.Seed(Shape<Area>(handle)),
            name => _logger.LogDebug("Area seeder {Seeder} ran for {Area}", name, area));

    public void SeedCell(FullCellId cell, RawEntity scope)
        => Run(SeederKind.Cell, _cellSeeders, scope, static (seeder, handle) => seeder.Seed(Shape<Cell>(handle)),
            name => _logger.LogDebug("Cell seeder {Seeder} ran for {Cell}", name, cell));

    public void Dispose() => _pinnedDelegates.Dispose();

    private void Run<TSeeder>(SeederKind kind, TSeeder[] seeders, RawEntity scope, Action<TSeeder, EntityHandle> seed,
        Action<string> ran)
        where TSeeder : class
    {
        var handle = new EntityHandle(scope, _api);

        foreach (var seeder in seeders)
        {
            try
            {
                // Same authoring context as the mod tick, so what a seeder writes is the server's.
                using var _ = ComponentWriteContext.EnterServerAuthoring(_netTime.GetCurrentTime(), _changes);
                seed(seeder, handle);
                ran(seeder.GetType().FullName!);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "{Kind} seeder {Seeder}.Seed of mod '{Mod}' threw for entity {Entity}, what it had left to seed is missing and the next seeder runs",
                    kind, seeder.GetType().FullName, seeder.GetType().Assembly.GetName().Name, scope.Id);
            }
        }
    }

    private void LogSeeders(SeederKind kind, object[] seeders)
    {
        foreach (var seeder in seeders)
            _logger.LogInformation("{Kind} seeder {Seeder}", kind, seeder.GetType().FullName);
    }

    private static T Shape<T>(EntityHandle handle) where T : struct, IArchetypeQueryable => new() { Handle = handle };
}
