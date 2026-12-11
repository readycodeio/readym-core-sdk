namespace ReadyM.BugReports;

public enum BugReportDraftCheck
{
    Valid,
    TitleMissing,
    TitleTooLong,
    DescriptionTooLong,
    ScreenshotNotAPng,
    ScreenshotTooLarge,
}
