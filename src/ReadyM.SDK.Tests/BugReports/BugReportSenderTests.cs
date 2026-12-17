using System.Net;
using System.Text;
using System.Text.Json;

using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

public sealed class BugReportSenderTests
{
    private const string Api = "https://api.example.test";
    private const string UploadUrl = "https://functions.example.test/api/bug-reports";
    private static readonly byte[] Png = BugReportDraftTests.Png;

    [Fact]
    public async Task AsksTheApiWhereToSendThenPostsTheReportThere()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.File("game.log"), "line one\nline two\n");
        var handler = Server();

        var result = await Sender(handler, logFiles: [temp.File("game.log")])
            .SendBugReport("The door ate my horse", "It did.", BugReportKind.Ordinary, Png);

        Assert.Equal(BugReportSendResult.Sent, result);
        Assert.Equal(2, handler.Requests.Count);

        var ask = handler.Requests[0];
        Assert.Equal((HttpMethod.Get, Api + "/api/bug-reports/upload-url", "Bearer token-123"), (ask.Method, ask.Uri, ask.Authorization));

        var post = handler.Requests[1];
        Assert.Equal((HttpMethod.Post, UploadUrl, "Bearer token-123"), (post.Method, post.Uri, post.Authorization));
        Assert.StartsWith("multipart/form-data", post.ContentType);
        Assert.Equal(["report", "screenshot", "logs"], post.Parts.Select(p => p.Name));
        Assert.Equal("application/json", post.Parts[0].ContentType);
        Assert.Equal(("screenshot.png", "image/png"), (post.Parts[1].FileName, post.Parts[1].ContentType));
        Assert.Equal(Png, post.Parts[1].Body);
        Assert.Equal(("logs.txt", "text/plain"), (post.Parts[2].FileName, post.Parts[2].ContentType));
    }

    [Fact]
    public async Task TheReportPartCarriesTheFieldsAndTheContext()
    {
        var handler = Server();

        await Sender(handler).SendBugReport("  The door ate my horse  ", "It did.", BugReportKind.Ordinary, null);

        var report = JsonDocument.Parse(handler.Requests[1].Parts[0].Body).RootElement;
        Assert.Equal("The door ate my horse", report.GetProperty("title").GetString());
        Assert.Equal("It did.", report.GetProperty("description").GetString());
        Assert.Equal("Oblivion", report.GetProperty("game").GetString());
        Assert.Equal("1.3.1", report.GetProperty("modVersion").GetString());
        Assert.Equal("player-7", report.GetProperty("playerId").GetString());
        Assert.Equal("eu-1", report.GetProperty("server").GetString());
        Assert.Equal("2026-12-11T10:00:00.0000000+00:00", report.GetProperty("createdAt").GetString());
    }

    [Theory]
    [InlineData(BugReportKind.Ordinary, false, false)]
    [InlineData(BugReportKind.BlocksProgress, true, false)]
    [InlineData(BugReportKind.Exploit, false, true)]
    public async Task TheKindGoesOverTheWireAsTwoFlags(BugReportKind kind, bool blocks, bool exploitable)
    {
        var handler = Server();

        await Sender(handler).SendBugReport("title", null, kind, null);

        var report = JsonDocument.Parse(handler.Requests[1].Parts[0].Body).RootElement;
        Assert.Equal(blocks, report.GetProperty("blocksProgression").GetBoolean());
        Assert.Equal(exploitable, report.GetProperty("exploitable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, report.GetProperty("description").ValueKind);
    }

    [Fact]
    public async Task TheLogsAreOneTextWithEachFilesTailUnderItsName()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.File("first.log"), "0123456789");
        File.WriteAllText(temp.File("second.log"), "abc");
        var handler = Server();

        await Sender(handler, logFiles: [temp.File("first.log"), temp.File("missing.log"), temp.File("second.log")], maxLogBytes: 4)
            .SendBugReport("title", null, BugReportKind.Ordinary, null);

        var logs = Encoding.UTF8.GetString(handler.Requests[1].Parts.Single(p => p.Name == "logs").Body);
        Assert.Equal("===== first.log =====\n6789\n===== second.log =====\nabc\n", logs);
    }

    [Fact]
    public async Task WithNoLogFileToReadThereIsNoLogsPart()
    {
        using var temp = new TempDirectory();
        var handler = Server();

        await Sender(handler, logFiles: [temp.File("missing.log")]).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(["report"], handler.Requests[1].Parts.Select(p => p.Name));
    }

    [Theory]
    [InlineData("", null, BugReportSendResult.TitleMissing)]
    [InlineData(null, null, BugReportSendResult.TitleMissing)]
    [InlineData("101", null, BugReportSendResult.TitleTooLong)]
    [InlineData("title", "1001", BugReportSendResult.DescriptionTooLong)]
    public async Task AReportThatFailsACheckIsNotSent(string? title, string? description, BugReportSendResult expected)
    {
        var handler = Server();
        title = title == "101" ? new string('a', 101) : title;
        description = description == "1001" ? new string('a', 1001) : description;

        var result = await Sender(handler).SendBugReport(title!, description, BugReportKind.Ordinary, null);

        Assert.Equal(expected, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task AScreenshotThatIsNotAPngIsNotSent()
    {
        var handler = Server();

        var result = await Sender(handler).SendBugReport("title", null, BugReportKind.Ordinary, [1, 2, 3]);

        Assert.Equal(BugReportSendResult.ScreenshotNotAPng, result);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(null, "token-123")]
    [InlineData(Api, null)]
    public async Task WithoutTheApiOrATokenNothingIsSent(string? api, string? token)
    {
        var handler = Server();

        var result = await Sender(handler, api: api, token: token).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(BugReportSendResult.NotConfigured, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ASecondReportRightAfterTheFirstIsRefusedUntilTheIntervalHasPassed()
    {
        var handler = Server();
        var clock = new MovingClock(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var sender = Sender(handler, clock: clock, interval: TimeSpan.FromSeconds(10));

        Assert.Equal(BugReportSendResult.Sent, await sender.SendBugReport("one", null, BugReportKind.Ordinary, null));
        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal(BugReportSendResult.TooSoon, await sender.SendBugReport("two", null, BugReportKind.Ordinary, null));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(BugReportSendResult.Sent, await sender.SendBugReport("three", null, BugReportKind.Ordinary, null));

        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task AReportThatFailedACheckDoesNotStartTheInterval()
    {
        var handler = Server();
        var sender = Sender(handler, interval: TimeSpan.FromSeconds(10));

        Assert.Equal(BugReportSendResult.TitleMissing, await sender.SendBugReport("", null, BugReportKind.Ordinary, null));
        Assert.Equal(BugReportSendResult.Sent, await sender.SendBugReport("title", null, BugReportKind.Ordinary, null));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task WhenTheApiRefusesToSayWhereNothingIsPosted(HttpStatusCode status)
    {
        var handler = new RecordingHttpHandler(_ => new HttpResponseMessage(status));

        var result = await Sender(handler, logger: new CapturingLogger()).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(BugReportSendResult.Rejected, result);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"url\":\"ftp://files.example.test/x\"}")]
    [InlineData("{\"url\":\"not a url\"}")]
    [InlineData("not json")]
    public async Task AnAnswerThatNamesNoHttpUrlIsARefusal(string body)
    {
        var handler = new RecordingHttpHandler(_ => RecordingHttpHandler.Json(body));

        var result = await Sender(handler, logger: new CapturingLogger()).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(BugReportSendResult.Rejected, result);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AReportTheServerRefusesIsRejected(HttpStatusCode status)
    {
        var handler = Server(upload: status);

        var result = await Sender(handler, logger: new CapturingLogger()).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(BugReportSendResult.Rejected, result);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task TheUploadTicketIsUsedAndNeverLogged(HttpStatusCode upload)
    {
        // The log is one of the files a report carries, so a ticket in it would travel with the next report.
        var logger = new CapturingLogger();
        var handler = new RecordingHttpHandler(request => request.Method == HttpMethod.Get
            ? RecordingHttpHandler.Json("{\"url\":\"" + UploadUrl + "?ticket=5.123.secret\"}")
            : new HttpResponseMessage(upload));

        await Sender(handler, logger: logger).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(UploadUrl + "?ticket=5.123.secret", handler.Requests[1].Uri);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("secret"));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains(UploadUrl));
    }

    [Fact]
    public async Task AServerThatCannotBeReachedIsUnreachable()
    {
        var handler = new RecordingHttpHandler(_ => throw new HttpRequestException("no route"));

        var result = await Sender(handler, logger: new CapturingLogger()).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(BugReportSendResult.Unreachable, result);
    }

    [Fact]
    public async Task ATimeoutIsUnreachable()
    {
        var handler = new RecordingHttpHandler(_ => throw new TaskCanceledException("timed out"));

        var result = await Sender(handler, logger: new CapturingLogger()).SendBugReport("title", null, BugReportKind.Ordinary, null);

        Assert.Equal(BugReportSendResult.Unreachable, result);
    }

    [Fact]
    public async Task TheCallersCancellationIsNotSwallowed()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Sender(Server()).SendBugReport("title", null, BugReportKind.Ordinary, null, cancelled.Token));
    }

    private static RecordingHttpHandler Server(HttpStatusCode upload = HttpStatusCode.Created)
        => new(request => request.Method == HttpMethod.Get
            ? RecordingHttpHandler.Json("{\"url\":\"" + UploadUrl + "\"}")
            : new HttpResponseMessage(upload));

    private static BugReportSender Sender(RecordingHttpHandler handler, string? api = Api, string? token = "token-123",
                                          string[]? logFiles = null, long maxLogBytes = 1024, TimeProvider? clock = null,
                                          TimeSpan interval = default, Microsoft.Extensions.Logging.ILogger? logger = null)
        => new(new BugReportSettings(api, token, logFiles ?? [], maxLogBytes, interval),
               new FixedContext(), new HttpClient(handler),
               clock ?? new FixedClock(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero)),
               logger ?? new FailOnErrorLogger());

    private sealed class FixedContext : IBugReportContextSource
    {
        public BugReportContext Current() => new("Oblivion", "1.3.1", "player-7", "eu-1");
    }

    private sealed class MovingClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
