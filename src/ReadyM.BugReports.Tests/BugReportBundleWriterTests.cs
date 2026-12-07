using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ReadyM.BugReports.Tests;

public sealed class BugReportBundleWriterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 13, 45, 30, TimeSpan.Zero);

    [Fact]
    public void WritesAReportDirectoryNamedForItsTimeAndId()
    {
        using var temp = new TempDirectory();
        var bundle = Writer(temp, []).Write(Draft(), Context(), screenshotPath: null);

        Assert.Equal(temp.File("outbox"), Path.GetDirectoryName(bundle.Directory));
        Assert.Equal($"20261207-134530-{bundle.Id}", Path.GetFileName(bundle.Directory));
        Assert.Matches("^[0-9a-f]{32}$", bundle.Id);
        Assert.Equal(Path.Combine(bundle.Directory, "report.json"), bundle.ReportPath);
    }

    [Fact]
    public void ReportJsonCarriesTheDraftAndTheContext()
    {
        using var temp = new TempDirectory();
        var draft = new BugReportDraft("Fell through the floor", attachLogs: false, attachScreenshot: false, blocksProgression: true);

        var bundle = Writer(temp, []).Write(draft, Context(), screenshotPath: null);
        var root = ReportJson(bundle);

        Assert.Equal(bundle.Id, root.GetProperty("id").GetString());
        Assert.Equal("2026-12-07T13:45:30.0000000+00:00", root.GetProperty("createdAt").GetString());
        Assert.Equal("some-game", root.GetProperty("game").GetString());
        Assert.Equal("1.2.3", root.GetProperty("modVersion").GetString());
        Assert.Equal("player-7", root.GetProperty("playerId").GetString());
        Assert.Equal("10.0.0.1:9050", root.GetProperty("server").GetString());
        Assert.Equal("Fell through the floor", root.GetProperty("details").GetString());
        Assert.True(root.GetProperty("blocksProgression").GetBoolean());
        Assert.False(root.GetProperty("hasScreenshot").GetBoolean());
        Assert.Equal(0, root.GetProperty("logs").GetArrayLength());
    }

    [Fact]
    public void AnUnknownPlayerAndServerAreNull()
    {
        using var temp = new TempDirectory();

        var bundle = Writer(temp, []).Write(Draft(), new BugReportContext("some-game", "1.2.3", null, null), null);
        var root = ReportJson(bundle);

        Assert.Equal(JsonValueKind.Null, root.GetProperty("playerId").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("server").ValueKind);
    }

    [Fact]
    public void CopiesTheScreenshotWhenAskedAndOneWasTaken()
    {
        using var temp = new TempDirectory();
        File.WriteAllBytes(temp.File("shot.png"), [1, 2, 3]);

        var bundle = Writer(temp, []).Write(Draft(attachScreenshot: true), Context(), temp.File("shot.png"));

        Assert.Equal(Path.Combine(bundle.Directory, "screenshot.png"), bundle.ScreenshotPath);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(bundle.ScreenshotPath!));
        Assert.True(ReportJson(bundle).GetProperty("hasScreenshot").GetBoolean());
    }

    [Fact]
    public void LeavesTheScreenshotOutWhenNotAsked()
    {
        using var temp = new TempDirectory();
        File.WriteAllBytes(temp.File("shot.png"), [1, 2, 3]);

        var bundle = Writer(temp, []).Write(Draft(attachScreenshot: false), Context(), temp.File("shot.png"));

        Assert.Null(bundle.ScreenshotPath);
        Assert.Equal(["report.json"], Directory.GetFiles(bundle.Directory).Select(Path.GetFileName));
    }

    [Fact]
    public void AskingForAScreenshotWhenNoneWasTakenSendsWithout()
    {
        using var temp = new TempDirectory();

        var bundle = Writer(temp, []).Write(Draft(attachScreenshot: true), Context(), screenshotPath: null);

        Assert.Null(bundle.ScreenshotPath);
        Assert.False(ReportJson(bundle).GetProperty("hasScreenshot").GetBoolean());
    }

    [Fact]
    public void ZipsTheTailOfEveryLogFile()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.File("game.log"), "0123456789");
        Directory.CreateDirectory(temp.File("other"));
        File.WriteAllText(temp.File("other/net.log"), "abc");

        var bundle = Writer(temp, [temp.File("game.log"), temp.File("other/net.log")], maxLogBytes: 4)
            .Write(Draft(attachLogs: true), Context(), screenshotPath: null);

        Assert.Equal(Path.Combine(bundle.Directory, "logs.zip"), bundle.LogsPath);
        Assert.Equal(new Dictionary<string, string> { ["game.log"] = "6789", ["net.log"] = "abc" }, ZipEntries(bundle.LogsPath!));
        Assert.Equal(["game.log", "net.log"],
                     ReportJson(bundle).GetProperty("logs").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void TwoLogsWithTheSameNameBothGoIn()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.File("a"));
        Directory.CreateDirectory(temp.File("b"));
        File.WriteAllText(temp.File("a/x.log"), "first");
        File.WriteAllText(temp.File("b/x.log"), "second");

        var bundle = Writer(temp, [temp.File("a/x.log"), temp.File("b/x.log")])
            .Write(Draft(attachLogs: true), Context(), screenshotPath: null);

        Assert.Equal(new Dictionary<string, string> { ["x.log"] = "first", ["2-x.log"] = "second" },
                     ZipEntries(bundle.LogsPath!));
    }

    [Fact]
    public void AnUnreadableLogIsLeftOutAndTheRestGoIn()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.File("there.log"), "here");
        var logger = new CapturingLogger();

        var bundle = Writer(temp, [temp.File("gone.log"), temp.File("there.log")], logger: logger)
            .Write(Draft(attachLogs: true), Context(), screenshotPath: null);

        Assert.Equal(new Dictionary<string, string> { ["there.log"] = "here" }, ZipEntries(bundle.LogsPath!));
        Assert.Equal(["there.log"], ReportJson(bundle).GetProperty("logs").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("gone.log"));
    }

    [Fact]
    public void LogsAskedForButNoneReadableMeansNoZip()
    {
        using var temp = new TempDirectory();

        var bundle = Writer(temp, [temp.File("gone.log")], logger: new CapturingLogger())
            .Write(Draft(attachLogs: true), Context(), screenshotPath: null);

        Assert.Null(bundle.LogsPath);
        Assert.Equal(["report.json"], Directory.GetFiles(bundle.Directory).Select(Path.GetFileName));
    }

    [Fact]
    public void NoLogsAskedForMeansNoZip()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.File("game.log"), "x");

        var bundle = Writer(temp, [temp.File("game.log")]).Write(Draft(attachLogs: false), Context(), screenshotPath: null);

        Assert.Null(bundle.LogsPath);
        Assert.False(File.Exists(Path.Combine(bundle.Directory, "logs.zip")));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("x", 1001)]
    public void AnInvalidDraftIsRefusedAndNothingIsWritten(string details, int repeat)
    {
        using var temp = new TempDirectory();
        var draft = new BugReportDraft(string.Concat(Enumerable.Repeat(details, repeat)), true, true, false);

        Assert.Throws<ArgumentException>(() => Writer(temp, []).Write(draft, Context(), screenshotPath: null));
        Assert.False(Directory.Exists(temp.File("outbox")));
    }

    private static BugReportBundleWriter Writer(TempDirectory temp, string[] logs, long maxLogBytes = 1024,
                                                ILogger? logger = null)
        => new(new BugReportSettings(endpoint: null, bearerToken: null, temp.File("outbox"), logs, maxLogBytes),
               new FixedClock(Now), logger ?? new FailOnErrorLogger());

    private static BugReportDraft Draft(bool attachLogs = false, bool attachScreenshot = false)
        => new("Something broke", attachLogs, attachScreenshot, blocksProgression: false);

    private static BugReportContext Context() => new("some-game", "1.2.3", "player-7", "10.0.0.1:9050");

    private static JsonElement ReportJson(BugReportBundle bundle)
        => JsonDocument.Parse(File.ReadAllText(bundle.ReportPath)).RootElement.Clone();

    private static Dictionary<string, string> ZipEntries(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }
}
