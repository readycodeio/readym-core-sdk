using System.Net;
using Microsoft.Extensions.Logging;

namespace ReadyM.BugReports.Tests;

public sealed class BugReportSubmitterTests
{
    private const string Endpoint = "https://reports.example.test/v1/bug-reports";

    [Fact]
    public async Task WithNoEndpointTheReportStaysOnDiskAndNothingIsSent()
    {
        using var temp = new TempDirectory();
        var handler = new RecordingHttpHandler(HttpStatusCode.OK);
        var bundle = Bundle(temp, endpoint: null);

        var result = await Submitter(temp, endpoint: null, handler).SubmitAsync(bundle, CancellationToken.None);

        Assert.Equal(BugReportSubmitOutcome.SavedLocally, result.Outcome);
        Assert.Null(result.StatusCode);
        Assert.Equal(bundle.Directory, result.BundleDirectory);
        Assert.Empty(handler.Requests);
        Assert.True(Directory.Exists(bundle.Directory));
    }

    [Fact]
    public async Task PostsOneMultipartFormWithTheReportTheScreenshotAndTheLogs()
    {
        using var temp = new TempDirectory();
        var handler = new RecordingHttpHandler(HttpStatusCode.Created);
        var bundle = Bundle(temp, Endpoint, screenshot: true, logs: true);
        var report = File.ReadAllBytes(bundle.ReportPath);
        var screenshot = File.ReadAllBytes(bundle.ScreenshotPath!);
        var logs = File.ReadAllBytes(bundle.LogsPath!);

        await Submitter(temp, Endpoint, handler, bearer: "token-123").SubmitAsync(bundle, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(Endpoint, request.Uri);
        Assert.Equal("Bearer token-123", request.Authorization);
        Assert.StartsWith("multipart/form-data", request.ContentType);
        Assert.Equal(["report", "screenshot", "logs"], request.Parts.Select(p => p.Name));

        Assert.Equal("application/json", request.Parts[0].ContentType);
        Assert.Equal(report, request.Parts[0].Body);
        Assert.Equal(("screenshot.png", "image/png"), (request.Parts[1].FileName, request.Parts[1].ContentType));
        Assert.Equal(screenshot, request.Parts[1].Body);
        Assert.Equal(("logs.zip", "application/zip"), (request.Parts[2].FileName, request.Parts[2].ContentType));
        Assert.Equal(logs, request.Parts[2].Body);
    }

    [Fact]
    public async Task OnlyTheReportIsSentWhenNothingIsAttached()
    {
        using var temp = new TempDirectory();
        var handler = new RecordingHttpHandler(HttpStatusCode.OK);

        await Submitter(temp, Endpoint, handler).SubmitAsync(Bundle(temp, Endpoint), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(["report"], request.Parts.Select(p => p.Name));
        Assert.Null(request.Authorization);
    }

    [Fact]
    public async Task ASentReportIsDeletedFromDisk()
    {
        using var temp = new TempDirectory();
        var bundle = Bundle(temp, Endpoint, screenshot: true);

        var result = await Submitter(temp, Endpoint, new RecordingHttpHandler(HttpStatusCode.OK))
            .SubmitAsync(bundle, CancellationToken.None);

        Assert.Equal(BugReportSubmitOutcome.Sent, result.Outcome);
        Assert.Equal(200, result.StatusCode);
        Assert.False(Directory.Exists(bundle.Directory));
    }

    [Fact]
    public async Task ARefusalKeepsTheReportAndSaysWhatTheServerAnswered()
    {
        using var temp = new TempDirectory();
        var bundle = Bundle(temp, Endpoint);
        var logger = new CapturingLogger();

        var result = await Submitter(temp, Endpoint, new RecordingHttpHandler(HttpStatusCode.InternalServerError), logger: logger)
            .SubmitAsync(bundle, CancellationToken.None);

        Assert.Equal(BugReportSubmitOutcome.Rejected, result.Outcome);
        Assert.Equal(500, result.StatusCode);
        Assert.True(Directory.Exists(bundle.Directory));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("500"));
    }

    [Fact]
    public async Task NoAnswerKeepsTheReportAndIsUnreachable()
    {
        using var temp = new TempDirectory();
        var bundle = Bundle(temp, Endpoint);
        var logger = new CapturingLogger();

        var result = await Submitter(temp, Endpoint, RecordingHttpHandler.Throwing(new HttpRequestException("refused")), logger: logger)
            .SubmitAsync(bundle, CancellationToken.None);

        Assert.Equal(BugReportSubmitOutcome.Unreachable, result.Outcome);
        Assert.Null(result.StatusCode);
        Assert.True(Directory.Exists(bundle.Directory));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains(Endpoint));
    }

    [Fact]
    public async Task ATimeoutIsUnreachableToo()
    {
        using var temp = new TempDirectory();
        var bundle = Bundle(temp, Endpoint);

        var result = await Submitter(temp, Endpoint, RecordingHttpHandler.Throwing(new TaskCanceledException("timed out")),
                                     logger: new CapturingLogger())
            .SubmitAsync(bundle, CancellationToken.None);

        Assert.Equal(BugReportSubmitOutcome.Unreachable, result.Outcome);
    }

    [Fact]
    public async Task CancellingByTheCallerIsNotSwallowed()
    {
        using var temp = new TempDirectory();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Submitter(temp, Endpoint, new RecordingHttpHandler(HttpStatusCode.OK), logger: new CapturingLogger())
                .SubmitAsync(Bundle(temp, Endpoint), cancel.Token));
    }

    [Fact]
    public void AnEndpointThatIsNotAnAbsoluteHttpUrlIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Settings("not a url", "outbox"));
        Assert.Throws<ArgumentException>(() => Settings("ftp://example.test/x", "outbox"));
        Assert.Null(Settings("", "outbox").Endpoint);
        Assert.Null(Settings("   ", "outbox").Endpoint);
    }

    private static BugReportSettings Settings(string? endpoint, string outbox, string? bearer = null)
        => new(endpoint, bearer, outbox, [], 1024);

    private static BugReportBundle Bundle(TempDirectory temp, string? endpoint, bool screenshot = false, bool logs = false)
    {
        if (screenshot) File.WriteAllBytes(temp.File("shot.png"), [0x89, 1, 2, 3]);
        if (logs) File.WriteAllText(temp.File("game.log"), "log line");

        var writer = new BugReportBundleWriter(
            new BugReportSettings(endpoint, null, temp.File("outbox"), logs ? [temp.File("game.log")] : [], 1024),
            new FixedClock(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero)), new FailOnErrorLogger());

        return writer.Write(new BugReportDraft("It broke", logs, screenshot, false),
                            new BugReportContext("some-game", "1.0", null, null),
                            screenshot ? temp.File("shot.png") : null);
    }

    private static BugReportSubmitter Submitter(TempDirectory temp, string? endpoint, RecordingHttpHandler handler,
                                                string? bearer = null, ILogger? logger = null)
        => new(Settings(endpoint, temp.File("outbox"), bearer), new HttpClient(handler), logger ?? new FailOnErrorLogger());
}
