using Friflo.Engine.ECS;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Saves;

/// <summary>
/// A component that writes and reads its own save record and its own table row. Emitted by
/// <c>[DeriveSavableComponent]</c>, or written by hand for a component whose fields the generator does not cover.
/// </summary>
/// <exclude />
[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public interface ISavableComponent : ISaveSerializable, IComponent
{
    string SaveName { get; }
    ushort SaveVersion { get; }

    /// <summary>The component's table: the entity_id key, then the component's columns.</summary>
    TableDescriptor SaveTable { get; }

    /// <summary>Writes the component's columns of the row, after entity_id, in table order.</summary>
    void WriteRow(ref RowWriter row, ISaveWriteContext context);

    /// <summary>Reads the component's columns of the row, after entity_id; <c>context.Version</c> as in ReadSave.</summary>
    void ReadRow(ref RowReader row, ISaveLoadContext context);
}
