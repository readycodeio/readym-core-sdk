using System.Numerics;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer;
using ReadyM.Native.Container;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>RPCs one client sends to the others.</summary>
[RpcContracts]
public static partial class PeerRpcContracts
{
    [ClientToClients(RelayMode.GlobalOthers)]
    public static partial void PeerCouriers(
        Courier passed, [RpcInvalidArg(RpcArgMode.Skip)] Courier skipped, [RpcInvalidArg(RpcArgMode.Report)] Courier? reported, int after);

    [ClientToClients(RelayMode.GlobalOthers)]
    public static partial void PeerLists(NativeList<int>.ReadOnly numbers, IReadOnlyList<string> words, int after);

    [ClientToClients(RelayMode.GlobalOthers)]
    public static partial void PeerNullables(
        int? number, PlayerId? player, Vector3? at, Urgency? urgency, Address? to, Nullables value, IReadOnlyList<int?>? numbers, string? note,
        int after);
}
