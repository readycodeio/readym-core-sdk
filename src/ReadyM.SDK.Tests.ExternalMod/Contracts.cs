using System.Numerics;
using ReadyM.Api.Multiplayer.Generators;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>An RPC both ways, declared in another assembly than its handlers, as a mod's shared project does.</summary>
[RpcContracts]
public static partial class BellRpcContracts
{
    [ClientToServer, ServerToClient] public static partial void Ring(int times);
}

public enum ShoutReject
{
    TooLoud = 1,
}

/// <summary>An event whose handlers throw at the stage it names, in the tests of what a throwing handler costs.</summary>
[GameEvent(Replication.Anyone, Scope = EventScope.Server, Reject = typeof(ShoutReject))]
public partial struct ShoutEvent
{
    public partial int ThrowsAt { get; set; }
}

/// <summary>Why a delivery was refused, which is a value of two parts.</summary>
[DeriveINetworkSerializable]
public partial struct DeliveryReject : INetworkSerializable
{
    public int Code;
    public string? Text;
}

/// <summary>An event with a member of every kind that is read in its own way.</summary>
[GameEvent(Replication.Anyone, Scope = EventScope.Server, Reject = typeof(DeliveryReject))]
public partial struct DeliveryEvent
{
    public partial int Number { get; set; }

    public partial Vector3 At { get; set; }

    public partial Address To { get; set; }

    public partial Courier By { get; set; }

    public partial string Note { get; set; }
}

/// <summary>An event about two entities, one of which may be missing, with a bool.</summary>
[GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]
public partial struct HandoverEvent
{
    [Subject] public partial Courier From { get; set; }

    public partial Courier? To { get; set; }

    public partial bool Signed { get; set; }

    public partial int Count { get; set; }
}
