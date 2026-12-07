namespace ReadyM.BugReports.Tests;

public sealed class BugReportDraftTests
{
    [Fact]
    public void ALimitOfExactlyAThousandCharactersIsValid()
    {
        Assert.Equal(1000, BugReportDraft.MaxDetailsLength);
        Assert.Equal(BugReportDraftCheck.Valid, Draft(new string('a', 1000)).Check());
    }

    [Fact]
    public void OneCharacterOverTheLimitIsTooLong()
        => Assert.Equal(BugReportDraftCheck.DetailsTooLong, Draft(new string('a', 1001)).Check());

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void DetailsWithNothingButWhitespaceAreEmpty(string details)
        => Assert.Equal(BugReportDraftCheck.DetailsEmpty, Draft(details).Check());

    [Fact]
    public void TheLimitCountsCharactersNotBytes()
        => Assert.Equal(BugReportDraftCheck.Valid, Draft(new string('ż', 1000)).Check());

    [Fact]
    public void KeepsEveryFlagAsGiven()
    {
        var draft = new BugReportDraft("x", attachLogs: false, attachScreenshot: true, blocksProgression: true);

        Assert.Equal("x", draft.Details);
        Assert.False(draft.AttachLogs);
        Assert.True(draft.AttachScreenshot);
        Assert.True(draft.BlocksProgression);
    }

    [Fact]
    public void NullDetailsAreRefused()
        => Assert.Throws<ArgumentNullException>(() => new BugReportDraft(null!, true, true, false));

    private static BugReportDraft Draft(string details) => new(details, true, true, false);
}
