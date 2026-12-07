namespace ReadyM.BugReports;

/// <summary>A submitted report's outcome, the server's HTTP status when it answered, and where its files are.</summary>
public readonly struct BugReportSubmitResult
{
    public BugReportSubmitResult(BugReportSubmitOutcome outcome, int? statusCode, string bundleDirectory)
    {
        Outcome = outcome;
        StatusCode = statusCode;
        BundleDirectory = bundleDirectory;
    }

    public BugReportSubmitOutcome Outcome { get; }

    public int? StatusCode { get; }

    public string BundleDirectory { get; }
}
