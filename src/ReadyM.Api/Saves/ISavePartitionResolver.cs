using Friflo.Engine.ECS;

namespace ReadyM.Api.Saves;

/// <summary>
/// Decides which save partition an entity belongs to.
/// </summary>
internal interface ISavePartitionResolver
{
    /// <summary>
    /// The entity's partition, or null when it is not saved: it has no
    /// <see cref="SaveLayerComponent"/>, or its layer cannot be placed. The reason a layered entity
    /// cannot be placed is reported to <paramref name="diagnostics"/> when given.
    /// </summary>
    SavePartition? Resolve(Entity entity, ISaveDiagnosticCollector? diagnostics = null);
}
