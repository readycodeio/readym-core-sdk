using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>Deferred work on the server's tick.</summary>
[SdkExport]
public interface ITimers
{
    /// <summary>Calls the callback once, on the first server tick at least this many seconds from now.</summary>
    void After(double seconds, Action callback);
}
