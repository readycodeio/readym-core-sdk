using System.Numerics;
using Friflo.Engine.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.Generators;
using ReadyM.Native.Container;

namespace ReadyM.SDK.Tests.Client.Fixtures;

/// <summary>A networked component with a field of most kinds.</summary>
[DeriveINetworkedComponent]
internal partial struct ManyFieldsComponent : INetworkedComponent
{
    private int _count;
    private RawEntity _target;
    private string? _name;
    private Vector3 _position;
    private NativeString64 _label;
    private NativeList<int> _hits;
    private PlayerId _player;
    private AreaId _area;
    private CellId _cell;
    private DimensionId _dimension;
    private FullAreaId _fullArea;
    private FullCellId _fullCell;
}
