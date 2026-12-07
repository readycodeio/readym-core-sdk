namespace ReadyM.BugReports;

/// <summary>What became of a submitted report.</summary>
public enum BugReportSubmitOutcome
{
    /// <summary>The server took it; its files are deleted.</summary>
    Sent,

    /// <summary>No endpoint is configured; its files stay in the outbox.</summary>
    SavedLocally,

    /// <summary>The server answered with an error; its files stay in the outbox.</summary>
    Rejected,

    /// <summary>The server did not answer; its files stay in the outbox.</summary>
    Unreachable,
}
