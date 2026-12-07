namespace ReadyM.BugReports;

/// <summary>One report on disk: a directory holding <c>report.json</c>, and the screenshot and logs when attached.</summary>
public sealed class BugReportBundle
{
    internal BugReportBundle(string id, string directory, string reportPath, string? screenshotPath, string? logsPath)
    {
        Id = id;
        Directory = directory;
        ReportPath = reportPath;
        ScreenshotPath = screenshotPath;
        LogsPath = logsPath;
    }

    public string Id { get; }

    public string Directory { get; }

    public string ReportPath { get; }

    public string? ScreenshotPath { get; }

    public string? LogsPath { get; }
}
