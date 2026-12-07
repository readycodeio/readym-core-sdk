namespace ReadyM.BugReports;

/// <summary>Whether a draft can be sent, and if not, why.</summary>
public enum BugReportDraftCheck
{
    Valid,
    DetailsEmpty,
    DetailsTooLong,
}
