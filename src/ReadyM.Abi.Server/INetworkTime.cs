using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>The relay's network clock.</summary>
[SdkExport]
public interface INetworkTime
{
    /// <summary>The current network tick.</summary>
    uint GetCurrentTime();
}
