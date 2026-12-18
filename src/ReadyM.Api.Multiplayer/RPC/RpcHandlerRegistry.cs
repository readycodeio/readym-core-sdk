using System.ComponentModel;

namespace ReadyM.Api.Multiplayer.RPC;

/// <summary>Which half of an RPC a class implements, which decides the container it belongs in.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum RpcSide
{
    Client,
    Server
}

