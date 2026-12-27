using System.ComponentModel;

namespace ReadyM.Api.Saves;

/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public interface ISaveSerializable
{
    void WriteSave(ISaveWriter writer, in SaveSerializationContext context);
    void ReadSave(ISaveReader reader, in SaveSerializationContext context);
}
