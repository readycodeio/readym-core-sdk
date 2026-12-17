namespace ReadyM.SDK.Client.BugReports;

/// <summary>What kind of bug a report is about. A report is one of these, never two.</summary>
public enum BugReportKind
{
    Ordinary,

    /// <summary>The player cannot go on playing.</summary>
    BlocksProgress,

    /// <summary>The bug can be used to cheat or to harm others.</summary>
    Exploit,
}
