namespace ReadyM.SDK.Client.BugReports;

/// <summary>The JSON part of a report, as the server reads it.</summary>
internal sealed class BugReportDocument
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }

    // The kind goes over the wire as the two flags the server stores. At most one is set.
    public bool BlocksProgression { get; set; }
    public bool Exploitable { get; set; }

    public string Game { get; set; } = "";
    public string ModVersion { get; set; } = "";
    public string? PlayerId { get; set; }
    public string? Server { get; set; }
    public string CreatedAt { get; set; } = "";
}
