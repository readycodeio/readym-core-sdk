using System.ComponentModel;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Components;
using ReadyM.Api.ECS.Values;

namespace ReadyM.Api.Saves;

/// <summary>Writes an entity as its persistent id, and reads it back. Called by generated code.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SaveEntityRefCodec
{
    public static void Write(ISaveWriter writer, Entity entity, in SaveSerializationContext context)
    {
        var id = PersistentId.None;
        if (!entity.IsNull)
        {
            if (!entity.TryGetComponent<PersistentIdComponent>(out var pid))
                context.Diagnostics.Report(new SaveDiagnostic(
                    SaveDiagnosticPhase.Write, SaveDiagnosticCode.DroppedNonPersistedReference, null, entity.Id, null));
            else if (MayReference(entity, in context))
                id = pid.Id;
            else
                context.Diagnostics.Report(new SaveDiagnostic(
                    SaveDiagnosticPhase.Write, SaveDiagnosticCode.DroppedCrossLayerReference, pid.Id, entity.Id, null));
        }

        id.WriteSave(writer, in context);
    }

    public static Entity Read(ISaveReader reader, in SaveSerializationContext context)
    {
        var id = default(PersistentId);
        id.ReadSave(reader, in context);
        if (id == PersistentId.None)
            return default;

        var entity = context.Loaded!.Resolve(id);
        if (entity.IsNull)
            entity = ResolveFromWorld(id, in context);

        if (entity.IsNull)
            context.Diagnostics.Report(new SaveDiagnostic(
                SaveDiagnosticPhase.Load, SaveDiagnosticCode.UnresolvedEntityReference, id, null, null));

        return entity;
    }

    private static Entity ResolveFromWorld(PersistentId id, in SaveSerializationContext context)
    {
        var matches = context.World!.ComponentIndex<PersistentIdComponent, PersistentId>()[id];
        return matches.Count == 1 && MayReference(matches[0], in context) ? matches[0] : default;
    }

    private static bool MayReference(Entity target, in SaveSerializationContext context)
        => context.Partitions.Resolve(target) is { } partition && SaveLayerRules.MayReference(context.Partition, partition);
}
