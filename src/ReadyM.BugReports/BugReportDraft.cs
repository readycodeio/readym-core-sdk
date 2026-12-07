namespace ReadyM.BugReports;

/// <summary>What the player filled in.</summary>
public sealed class BugReportDraft
{
    /// <summary>The most characters the details may hold.</summary>
    public const int MaxDetailsLength = 1000;

    public BugReportDraft(string details, bool attachLogs, bool attachScreenshot, bool blocksProgression)
    {
        Details = details ?? throw new ArgumentNullException(nameof(details));
        AttachLogs = attachLogs;
        AttachScreenshot = attachScreenshot;
        BlocksProgression = blocksProgression;
    }

    /// <summary>What happened, in the player's words.</summary>
    public string Details { get; }

    public bool AttachLogs { get; }

    public bool AttachScreenshot { get; }

    /// <summary>The bug stops the player from progressing, which marks the report critical.</summary>
    public bool BlocksProgression { get; }

    public BugReportDraftCheck Check()
    {
        if (string.IsNullOrWhiteSpace(Details)) return BugReportDraftCheck.DetailsEmpty;
        if (Details.Length > MaxDetailsLength) return BugReportDraftCheck.DetailsTooLong;

        return BugReportDraftCheck.Valid;
    }
}
