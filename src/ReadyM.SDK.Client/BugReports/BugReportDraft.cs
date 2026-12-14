namespace ReadyM.SDK.Client.BugReports;

/// <summary>What the caller gave for one report, and whether it may be sent.</summary>
public sealed class BugReportDraft
{
    public const int MaxTitleLength = 100;
    public const int MaxDescriptionLength = 1000;
    public const int MaxScreenshotBytes = 8 * 1024 * 1024;

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public BugReportDraft(string title, string? description, BugReportKind kind, byte[]? screenshot)
    {
        Title = (title ?? "").Trim();
        Description = description;
        Kind = kind;
        Screenshot = screenshot;
    }

    /// <summary>Trimmed of the whitespace around it.</summary>
    public string Title { get; }

    public string? Description { get; }
    public BugReportKind Kind { get; }
    public byte[]? Screenshot { get; }

    public BugReportDraftCheck Check()
    {
        if (Title.Length == 0) return BugReportDraftCheck.TitleMissing;
        if (Title.Length > MaxTitleLength) return BugReportDraftCheck.TitleTooLong;
        if (Description is { Length: > MaxDescriptionLength }) return BugReportDraftCheck.DescriptionTooLong;
        if (Screenshot is null) return BugReportDraftCheck.Valid;
        if (Screenshot.Length > MaxScreenshotBytes) return BugReportDraftCheck.ScreenshotTooLarge;
        return StartsWithPngSignature(Screenshot) ? BugReportDraftCheck.Valid : BugReportDraftCheck.ScreenshotNotAPng;
    }

    private static bool StartsWithPngSignature(byte[] bytes)
    {
        if (bytes.Length < PngSignature.Length) return false;
        for (var i = 0; i < PngSignature.Length; i++)
            if (bytes[i] != PngSignature[i]) return false;
        return true;
    }
}
