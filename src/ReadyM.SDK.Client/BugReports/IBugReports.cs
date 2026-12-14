namespace ReadyM.SDK.Client.BugReports;

/// <summary>
/// Sends a bug report to ReadyM. A mod asks its game's SDK for this and wires it to whatever UI its server has. The
/// logs and the context (game, version, player, server) are added by the SDK. Any thread.
/// </summary>
public interface IBugReports
{
    /// <summary>
    /// Sends one report. Never throws for what was passed or for the network: the result says what happened, and what
    /// the player is told is the caller's to decide.
    /// </summary>
    /// <param name="title">Required, <see cref="BugReportDraft.MaxTitleLength"/> characters at most.</param>
    /// <param name="description">Optional, <see cref="BugReportDraft.MaxDescriptionLength"/> characters at most.</param>
    /// <param name="screenshot">Optional, a PNG of at most <see cref="BugReportDraft.MaxScreenshotBytes"/> bytes.</param>
    Task<BugReportSendResult> SendBugReport(string title, string? description, BugReportKind kind, byte[]? screenshot,
                                            CancellationToken cancellation = default);

    /// <summary>
    /// The game window as a PNG, taken off the caller's thread, or null when it could not be taken. Take it before
    /// showing a window of your own, or that window is in it.
    /// </summary>
    Task<byte[]?> CaptureScreenshot(CancellationToken cancellation = default);
}
