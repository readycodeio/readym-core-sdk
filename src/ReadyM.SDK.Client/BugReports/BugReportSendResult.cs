namespace ReadyM.SDK.Client.BugReports;

/// <summary>What became of a report. Nothing of a report is kept on the player's machine, whatever the result.</summary>
public enum BugReportSendResult
{
    Sent,

    /// <summary>The game was not handed an API address or a token, so nothing was sent.</summary>
    NotConfigured,

    TitleMissing,
    TitleTooLong,
    DescriptionTooLong,
    ScreenshotNotAPng,
    ScreenshotTooLarge,

    /// <summary>Within <see cref="BugReportSettings.MinimumInterval"/> of the last report.</summary>
    TooSoon,

    /// <summary>The server answered, and not with a success. The report is dropped.</summary>
    Rejected,

    /// <summary>The server could not be reached. The report is dropped.</summary>
    Unreachable,
}
