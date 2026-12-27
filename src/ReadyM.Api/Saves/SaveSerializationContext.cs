using System.ComponentModel;
using Friflo.Engine.ECS;

namespace ReadyM.Api.Saves;

/// <summary>What serializers need from outside a value to write it to a save or read it back.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct SaveSerializationContext
{
    /// <summary>The schema version stamped on the component currently being read.</summary>
    public ushort Version { get; init; }

    /// <summary>Names dimensions across runs; null where no dimension is saved (metadata, tests).</summary>
    public IDimensionSaveNames? DimensionNames { get; init; }

    /// <summary>The partition being written or loaded.</summary>
    internal SavePartition Partition { get; init; }

    /// <summary>Decides the partition of any entity, for save code that compares one with <see cref="Partition"/>.</summary>
    internal ISavePartitionResolver Partitions { get; init; }

    /// <summary>The world saved or loaded into; null in a save of no entities.</summary>
    internal EntityStore? World { get; init; }

    /// <summary>The entities this load has created so far; null when writing.</summary>
    internal PersistentEntityMap? Loaded { get; init; }

    /// <summary>Where a loaded entity goes whose own scope is not saved.</summary>
    internal Entity? ServerScope { get; init; }

    internal ISaveDiagnosticCollector Diagnostics { get; init; }
}
