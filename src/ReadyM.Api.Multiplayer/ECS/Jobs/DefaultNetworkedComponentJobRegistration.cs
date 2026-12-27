using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Api.Multiplayer.ECS.Jobs;

internal class DefaultNetworkedComponentJobRegistration(
    INetworkedEntityManager netEntity,
    IPlayerIdProvider playerIdProvider,
    PredictionDeltaHooks predictionHooks,
    IInternedStringIndex internedStrings,
    ILogger logger) : INetworkedComponentJobRegistration
{
    private class RegisterJobsCallback(DefaultNetworkedComponentJobRegistration owner, NetworkedComponentJobRegistry jobRegistry) : INetworkedComponentRegistryCallback
    {
        public void AcceptModComponent(INetworkedComponentRegistry registry, ModComponentInfo info, string typeFullName)
        {
            // Nothing to do here, mod component jobs are registered elsewhere
        }

        public void AcceptComponent<T>(INetworkedComponentRegistry registry, T defaultValue = default)
            where T : struct, INetworkedComponent
        {
            var id = registry.GetNetworkedComponentId<T>();

            owner._logger.LogDebug("Registering jobs for: {ComponentType} with ID {Id}", typeof(T).Name, id);
            jobRegistry.RegisterApplyDeltaJob(id, new ApplyDeltaJob<T>(
                owner._netEntity, owner._playerIdProvider, owner._predictionHooks.For<T>(), owner._context, owner._logger));
            jobRegistry.RegisterApplySnapshotJob(id, new ApplySnapshotJob<T>(owner._netEntity, owner._context));
            jobRegistry.RegisterWriteSnapshotJob(id, new WriteSnapshotJob<T>(id, owner._context));
        }
    }

    private readonly ILogger _logger = logger;
    private readonly INetworkedEntityManager _netEntity = netEntity;
    private readonly IPlayerIdProvider _playerIdProvider = playerIdProvider;
    private readonly PredictionDeltaHooks _predictionHooks = predictionHooks;
    private readonly NetworkSerializationContext _context = new(internedStrings);

    public void Register(INetworkedComponentRegistry registry, NetworkedComponentJobRegistry jobRegistry)
    {
        registry.Accept(new RegisterJobsCallback(this, jobRegistry));
    }
}
