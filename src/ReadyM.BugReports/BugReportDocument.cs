namespace ReadyM.BugReports;

/// <summary>The shape of <c>report.json</c>, which is also the report part of an upload.</summary>
internal sealed class BugReportDocument
{
    public string Id { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string Game { get; set; } = "";
    public string ModVersion { get; set; } = "";
    public string? PlayerId { get; set; }
    public string? Server { get; set; }
    public string Details { get; set; } = "";
    public bool BlocksProgression { get; set; }
    public bool HasScreenshot { get; set; }
    public List<string> Logs { get; set; } = new();
}
