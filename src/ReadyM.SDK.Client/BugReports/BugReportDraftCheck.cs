namespace ReadyM.SDK.Client.BugReports;

public enum BugReportDraftCheck
{
    Valid,
    TitleMissing,
    TitleTooLong,
    DescriptionTooLong,
    ScreenshotNotAPng,
    ScreenshotTooLarge,
}
