using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Client.BugReports.Screenshots;

using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

public sealed class WindowScreenshotCaptureTests
{
    [Fact]
    public void AProcessWithNoWindowCapturesNothingAndSaysWhy()
    {
        var logger = new CapturingLogger();

        var result = new WindowScreenshotCapture(logger).TryCapture(out var screenshot);

        Assert.Null(screenshot);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Assert.Equal(ScreenshotCaptureResult.NoWindow, result);
            Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("no visible window"));
        }
        else
        {
            Assert.Equal(ScreenshotCaptureResult.NotWindows, result);
        }
    }
}
