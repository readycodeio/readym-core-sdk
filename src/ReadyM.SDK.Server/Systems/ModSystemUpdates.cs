using System.Diagnostics;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Services;
using System.Runtime.CompilerServices;
using ReadyM.Api.DI;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;

namespace ReadyM.SDK.Server.Systems;

/// <summary>Wraps the [Service]s that declared an update into a Friflo system.</summary>
internal sealed class ModSystemUpdates(IDependencyContainer services) : ModSystemBase
{
    private static readonly ConditionalWeakTable<IDependencyContainer, object> Wired = new();
    private IReadOnlyList<IUpdatingService>? _updating;

    private ulong _count;

    /// <summary>The mods' runtime has one board, which the server reads.</summary>
    private readonly WatchedServiceUpdates _updates = new(ModTimingsBoard.Shared);

    /// <summary>Registers the one updater a container needs, whichever mod asks first.</summary>
    public static void Wire(IDependencyContainer services)
    {
        if (Wired.TryGetValue(services, out _))
            return;

        Wired.Add(services, new object());
        services.RegisterSingleton<ModSystemBase>(new ModSystemUpdates(services));
    }

    protected override void OnUpdate(UpdateTick tick)
    {
        _updating ??= [.. ServiceRegistry.Resolve(services)];

        var moment = new UpdateTime(tick.DeltaTime, tick.Time, _count++);

        _updates.Update(_updating, in moment, Stopwatch.GetTimestamp());
    }
}
