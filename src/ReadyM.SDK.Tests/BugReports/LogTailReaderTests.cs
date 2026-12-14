using System.Text;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Client.BugReports.Logs;

using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

public sealed class LogTailReaderTests
{
    [Fact]
    public void ReadsTheWholeFileWhenItIsUnderTheCap()
    {
        using var temp = new TempDirectory();
        System.IO.File.WriteAllText(temp.File("a.log"), "hello");

        var tail = new LogTailReader(new FailOnErrorLogger()).ReadTail(temp.File("a.log"), 100);

        Assert.Equal("hello", Encoding.UTF8.GetString(tail!));
    }

    [Fact]
    public void ReadsOnlyTheLastBytesWhenTheFileIsOverTheCap()
    {
        using var temp = new TempDirectory();
        System.IO.File.WriteAllText(temp.File("a.log"), "0123456789");

        var tail = new LogTailReader(new FailOnErrorLogger()).ReadTail(temp.File("a.log"), 4);

        Assert.Equal("6789", Encoding.UTF8.GetString(tail!));
    }

    [Fact]
    public void ReadsAFileAnotherWriterStillHoldsOpen()
    {
        using var temp = new TempDirectory();
        using var writer = new FileStream(temp.File("live.log"), FileMode.Create, FileAccess.Write, FileShare.Read);
        writer.Write(Encoding.UTF8.GetBytes("line 1\nline 2\n"));
        writer.Flush();

        var tail = new LogTailReader(new FailOnErrorLogger()).ReadTail(temp.File("live.log"), 1024);

        Assert.Equal("line 1\nline 2\n", Encoding.UTF8.GetString(tail!));
    }

    [Fact]
    public void AMissingFileIsNullAndAWarning()
    {
        using var temp = new TempDirectory();
        var logger = new CapturingLogger();

        var tail = new LogTailReader(logger).ReadTail(temp.File("missing.log"), 1024);

        Assert.Null(tail);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("missing.log", entry.Message);
    }

    [Fact]
    public void ACapBelowOneIsRefused()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new LogTailReader(new FailOnErrorLogger()).ReadTail("x.log", 0));
}
