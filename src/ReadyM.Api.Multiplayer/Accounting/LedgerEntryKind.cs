namespace ReadyM.Api.Multiplayer.Accounting;

/// <summary>What a ledger entry tells its players.</summary>
internal enum LedgerEntryKind : byte
{
    EnterScope,
    LeaveScope,
    Create,
    Delete,
    OwnerChange,
    ScopeChange,
}
