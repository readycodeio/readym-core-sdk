using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>The server's log, as a mod writes to it.</summary>
[SdkExport]
public interface ILog
{
    /// <summary>Writes an informational line.</summary>
    void Info(string message);
}
