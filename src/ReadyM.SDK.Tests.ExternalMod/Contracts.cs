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
[NetworkedEvent(EventScope.Server, Policy.Anyone, Reject = typeof(ShoutReject))]
public partial struct ShoutEvent
{
    public int ThrowsAt { get; set; }
}
