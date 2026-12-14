using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Native.Container;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Seeding;

/// <summary>
/// The mods' seeders, in the order they are registered, and the one entry point the server runs them through. DI hands
/// each interface's seeders over in registration order, which is the mods' load order and, within one assembly, the
/// ordinal order of the services' full names; the constructor keeps that order, World seeders first, then Dimension,
/// Area, Cell. A seeder's index is the one Seed is called back with.
/// </summary>
internal sealed class ModSeederRegistry : IDisposable
{
    private readonly record struct RegisteredSeeder(SeederKind Kind, object Seeder);

    private readonly IEntityApi _api;
    private readonly INetworkTime _netTime;
    private readonly IChangeTrackingStore _changes;
    private readonly ILogger _logger;
    private readonly List<RegisteredSeeder> _registered = [];

    // Allocated at construction, zero when there are no seeders; Dispose frees it
    // FixMe(2026-10-20-twins-bindings-callbacks): the AOT side reads the seeders as SeederDescriptors in
    // ModPointersFixMe. The seeders cross through their own callback binding, and the descriptors go.
    private IntPtr _descriptorsFixMe;

    /// <summary>Resolved in Bind step 5, which builds the [Service]s registered under the seeder interfaces.</summary>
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

        _registered.AddRange(worldSeeders.Select(seeder => new RegisteredSeeder(SeederKind.World, seeder)));
        _registered.AddRange(dimensionSeeders.Select(seeder => new RegisteredSeeder(SeederKind.Dimension, seeder)));
        _registered.AddRange(areaSeeders.Select(seeder => new RegisteredSeeder(SeederKind.Area, seeder)));
        _registered.AddRange(cellSeeders.Select(seeder => new RegisteredSeeder(SeederKind.Cell, seeder)));

        {
            // FixMe(2026-10-20-twins-bindings-callbacks): the descriptors go with SeederDescriptor.
            _descriptorsFixMe = AllocateDescriptorsFixMe();
        }

        foreach (var seeder in _registered)
            _logger.LogInformation("{Kind} seeder {Seeder}", seeder.Kind, seeder.Seeder.GetType().FullName);
    }

    public int Count => _registered.Count;

    /// <summary>One descriptor per seeder, in <see cref="Seed"/>'s index order.</summary>
    /// <returns>This registry's memory, freed when the mods' container disposes it; zero when there are no seeders.</returns>
    // FixMe(2026-10-20-twins-bindings-callbacks): the AOT side reads the seeders as SeederDescriptors in
    // ModPointersFixMe. The seeders cross through their own callback binding, and the descriptors go.
    public IntPtr DescriptorsFixMe => _descriptorsFixMe;

    /// <summary>Runs seeder <paramref name="seeder"/> on a new scope entity. Game thread.</summary>
    /// <returns>1 when it ran, 0 when it threw.</returns>
    public byte Seed(int seeder, RawEntity scope)
    {
        var (kind, instance) = _registered[seeder];
        var handle = new EntityHandle(scope, _api);

        try
        {
            // Same authoring context as the mod tick, so what a seeder writes is the server's.
            using var _ = ComponentWriteContext.EnterServerAuthoring(_netTime.GetCurrentTime(), _changes);

            switch (kind)
            {
                case SeederKind.World:
                    ((IWorldSeeder)instance).Seed(Shape<World>(handle));
                    break;
                case SeederKind.Dimension:
                    ((IDimensionSeeder)instance).Seed(Shape<Dimension>(handle));
                    break;
                case SeederKind.Area:
                    ((IAreaSeeder)instance).Seed(Shape<Area>(handle));
                    break;
                case SeederKind.Cell:
                    ((ICellSeeder)instance).Seed(Shape<Cell>(handle));
                    break;
            }

            return 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Kind} seeder {Seeder} failed", kind, instance.GetType().FullName);
            return 0;
        }
    }

    /// <summary>Frees the descriptors, which the AOT side read once, in Bind step 6. A second call does nothing.</summary>
    public unsafe void Dispose()
    {
        {
            // FixMe(2026-10-20-twins-bindings-callbacks): the descriptors go with SeederDescriptor, and so does this
            // body.
            NativeMemory.Free((void*)_descriptorsFixMe);
            _descriptorsFixMe = IntPtr.Zero;
        }
    }

    /// <summary>One descriptor per seeder, each its kind and the seeder's type full name; zero when there are none.</summary>
    // FixMe(2026-10-20-twins-bindings-callbacks): the AOT side reads the seeders as SeederDescriptors in
    // ModPointersFixMe. The seeders cross through their own callback binding, and the descriptors go.
    private unsafe IntPtr AllocateDescriptorsFixMe()
    {
        if (_registered.Count == 0)
            return IntPtr.Zero;

        var descriptors = (SeederDescriptor*)NativeMemory.Alloc((nuint)_registered.Count, (nuint)sizeof(SeederDescriptor));

        for (var i = 0; i < _registered.Count; i++)
        {
            descriptors[i] = new SeederDescriptor
            {
                Kind = _registered[i].Kind,
                Seeder = new NativeString256(_registered[i].Seeder.GetType().FullName!, useWide: false),
            };
        }

        return (IntPtr)descriptors;
    }

    private static T Shape<T>(EntityHandle handle) where T : struct, IArchetypeQueryable => new() { Handle = handle };
}
