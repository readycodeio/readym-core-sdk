namespace ReadyM.Abi;

/// <summary>Status codes every ABI entry returns; the C header's RM_* values mirror these.</summary>
public static class RmStatus
{
    public const int Ok = 0;
    public const int Error = 1;
    public const int UnknownFunction = 2;
    public const int BadArgument = 3;
    public const int NoEntry = 4;
}
