namespace ReadyM.SDK.Client.BugReports.Screenshots;

public enum ScreenshotCaptureResult
{
    Captured,

    /// <summary>This process has no visible top-level window.</summary>
    NoWindow,

    /// <summary>Windows refused every way of reading the window.</summary>
    CaptureFailed,

    /// <summary>Not running on Windows, where capturing is implemented.</summary>
    NotWindows,
}
