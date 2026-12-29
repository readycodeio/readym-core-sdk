using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.Generators;
using ReadyM.Native.Container;

namespace ReadyM.SDK.Tests.Client.Fixtures;

/// <summary>A networked component of collections only.</summary>
[DeriveINetworkedComponent]
internal partial struct CollectionsComponent : INetworkedComponent
{
    private NativeList<int> _hits;
    private NativeDictionary<int, float, IntHash> _scores;
}
