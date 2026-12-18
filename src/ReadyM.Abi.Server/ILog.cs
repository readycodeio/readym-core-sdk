using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>The server's log, as a mod writes to it; each line names the mod that wrote it.</summary>
[SdkExport]
public interface ILog
{
    /// <summary>Writes an informational line.</summary>
    void Info(string message);

    /// <summary>Writes a warning.</summary>
    void Warn(string message);

    /// <summary>Writes an error.</summary>
    void Error(string message);
}
