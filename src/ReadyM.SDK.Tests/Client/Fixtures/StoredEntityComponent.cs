using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.Generators;

namespace ReadyM.SDK.Tests.Client.Fixtures;

/// <summary>A networked component that stores another entity.</summary>
[DeriveINetworkedComponent]
internal partial struct StoredEntityComponent : INetworkedComponent
{
    private RawEntity _target;
}
