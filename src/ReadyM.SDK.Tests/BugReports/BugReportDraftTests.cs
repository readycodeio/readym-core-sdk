using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

public sealed class BugReportDraftTests
{
    internal static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    [Fact]
    public void ATitleOfExactlyAHundredCharactersIsValid()
    {
        Assert.Equal(100, BugReportDraft.MaxTitleLength);
        Assert.Equal(BugReportDraftCheck.Valid, Draft(title: new string('a', 100)).Check());
    }

    [Fact]
    public void ATitleOneCharacterOverTheLimitIsTooLong()
        => Assert.Equal(BugReportDraftCheck.TitleTooLong, Draft(title: new string('a', 101)).Check());

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void ATitleWithNothingButWhitespaceIsMissing(string title)
        => Assert.Equal(BugReportDraftCheck.TitleMissing, Draft(title: title).Check());

    [Fact]
    public void TheDescriptionIsOptional()
        => Assert.Equal(BugReportDraftCheck.Valid, Draft(description: null).Check());

    [Fact]
    public void ADescriptionOfExactlyAThousandCharactersIsValid()
    {
        Assert.Equal(1000, BugReportDraft.MaxDescriptionLength);
        Assert.Equal(BugReportDraftCheck.Valid, Draft(description: new string('a', 1000)).Check());
    }

    [Fact]
    public void ADescriptionOneCharacterOverTheLimitIsTooLong()
        => Assert.Equal(BugReportDraftCheck.DescriptionTooLong, Draft(description: new string('a', 1001)).Check());

    [Fact]
    public void TheLimitsCountCharactersNotBytes()
        => Assert.Equal(BugReportDraftCheck.Valid, Draft(title: new string('ż', 100), description: new string('ż', 1000)).Check());

    [Fact]
    public void APngScreenshotIsValid()
        => Assert.Equal(BugReportDraftCheck.Valid, Draft(screenshot: Png).Check());

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0 })]   // a JPEG
    [InlineData(new byte[] { 0x89, 0x50, 0x4E })]                        // cut short
    public void AScreenshotThatIsNotAPngIsRefused(byte[] screenshot)
        => Assert.Equal(BugReportDraftCheck.ScreenshotNotAPng, Draft(screenshot: screenshot).Check());

    [Fact]
    public void AScreenshotOverTheSizeLimitIsRefused()
    {
        var big = new byte[BugReportDraft.MaxScreenshotBytes + 1];
        Png.AsSpan(0, 8).CopyTo(big);

        Assert.Equal(BugReportDraftCheck.ScreenshotTooLarge, Draft(screenshot: big).Check());
    }

    [Fact]
    public void KeepsWhatItWasGiven()
    {
        var draft = new BugReportDraft("title", "what happened", BugReportKind.Exploit, Png);

        Assert.Equal(("title", "what happened", BugReportKind.Exploit), (draft.Title, draft.Description, draft.Kind));
        Assert.Same(Png, draft.Screenshot);
    }

    private static BugReportDraft Draft(string title = "The door ate my horse", string? description = "It did.",
                                        byte[]? screenshot = null)
        => new(title, description, BugReportKind.Ordinary, screenshot);
}
