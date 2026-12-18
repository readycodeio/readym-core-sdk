namespace ReadyM.Abi;

/// <summary>What an <see cref="RmValue"/> holds. The C header's RM_* values mirror these.</summary>
public enum RmValueKind : uint
{
    Void = 0,
    Bool = 1,
    I32 = 2,
    U32 = 3,
    I64 = 4,
    F64 = 5,
    Str = 6,

    /// <summary>A function of the calling runtime's, which the receiver calls back through that runtime's Call.</summary>
    Ref = 7,
}
