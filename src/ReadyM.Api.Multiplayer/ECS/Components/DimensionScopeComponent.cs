using System.ComponentModel;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Attributes;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Generators;
using ReadyM.Native.Container;

namespace ReadyM.Api.Multiplayer.ECS.Components;

[EditorBrowsable(EditorBrowsableState.Never)]
[DeriveINetworkedComponent(emitDirtyMask: false), NativeComponent]
[StructLayout(LayoutKind.Sequential)]
public partial struct DimensionScopeComponent : IIndexedComponent<DimensionId>
{
    private byte _dirtyMask;
    private byte _apiMask;

    private DimensionId _id;

    /// <summary>Empty for a dimension with no name.</summary>
    private NativeString256 _name;

    public DimensionId GetIndexedValue()
        => _id;
}
