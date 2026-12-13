using ReadyM.Api.Multiplayer.Interop;

namespace ReadyM.Api.Multiplayer.ECS.Registry;

/// <summary>The networked delegates of one mod component, each null where the mod gave no pointer.</summary>
internal readonly struct NetworkedModComponentEntry
{
    public WriteSnapshotDelegate? WriteSnapshot { get; init; }
    public ReadSnapshotDelegate? ReadSnapshot { get; init; }
    public WriteDeltaDelegate? WriteDelta { get; init; }
    public ReadDeltaDelegate? ReadDelta { get; init; }

    /// <summary>Whether the component was changed from the API.</summary>
    public ChangedFromApiDelegate? ChangedFromApi { get; init; }
}
