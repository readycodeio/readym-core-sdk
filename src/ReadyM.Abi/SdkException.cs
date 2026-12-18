namespace ReadyM.Abi;

/// <summary>A call through the host failed; the message is the host's.</summary>
public sealed class SdkException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
