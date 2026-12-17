using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using static ReadyM.SDK.Client.BugReports.Screenshots.Win32Capture;

namespace ReadyM.SDK.Client.BugReports.Screenshots;

/// <summary>Captures this process's main window through Windows, whatever engine draws it.</summary>
public sealed class WindowScreenshotCapture(ILogger logger)
{
    public ScreenshotCaptureResult TryCapture(out Screenshot? screenshot)
    {
        screenshot = null;
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return ScreenshotCaptureResult.NotWindows;

        var window = FindMainWindow(out var width, out var height);
        if (window == IntPtr.Zero)
        {
            logger.LogWarning("Bug report: no visible window of this process to capture.");
            return ScreenshotCaptureResult.NoWindow;
        }

        var bgra = Capture(window, width, height);
        if (bgra is null)
        {
            logger.LogWarning("Bug report: Windows refused to capture the window {Width}x{Height}.", width, height);
            return ScreenshotCaptureResult.CaptureFailed;
        }

        // Shrunk to a full HD frame at most, and further while the PNG is still more than a report may carry: a
        // noisy frame compresses badly. The loop ends at the latest when the frame is one pixel.
        for (var factor = FrameScaler.FactorFor(width, height);; factor++)
        {
            var frame = FrameScaler.Shrink(bgra, width, height, factor, out var frameWidth, out var frameHeight);
            var png = PngEncoder.Encode(frame, frameWidth, frameHeight);
            if (png.Length > BugReportDraft.MaxScreenshotBytes && frameWidth * frameHeight > 1) continue;

            screenshot = new Screenshot(frameWidth, frameHeight, png);
            return ScreenshotCaptureResult.Captured;
        }
    }

    /// <summary>The largest visible top-level window this process owns, by client area.</summary>
    private static IntPtr FindMainWindow(out int width, out int height)
    {
        var processId = (uint)Process.GetCurrentProcess().Id;
        var best = IntPtr.Zero;
        long bestArea = 0;
        int bestWidth = 0, bestHeight = 0;

        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != processId || !IsWindowVisible(window) || GetWindow(window, GwOwner) != IntPtr.Zero)
                return true;

            if (!GetClientRect(window, out var rect)) return true;

            var area = (long)rect.Right * rect.Bottom;
            if (area > bestArea)
            {
                best = window;
                bestArea = area;
                bestWidth = rect.Right;
                bestHeight = rect.Bottom;
            }

            return true;
        }, IntPtr.Zero);

        width = bestWidth;
        height = bestHeight;
        return best;
    }

    /// <summary>Top-down BGRA pixels of the client area, or null when both ways of reading it failed.</summary>
    /// <remarks>
    /// PrintWindow with full content reads the window's own composed frame, a D3D12 swap chain included, and ignores
    /// windows over it; a BitBlt from the window's DC gives white there. A BitBlt from the screen is the fallback.
    /// </remarks>
    private static byte[]? Capture(IntPtr window, int width, int height)
    {
        var windowDc = GetDC(window);
        var memoryDc = CreateCompatibleDC(windowDc);
        var bitmap = CreateCompatibleBitmap(windowDc, width, height);
        var previous = SelectObject(memoryDc, bitmap);

        try
        {
            var captured = PrintWindow(window, memoryDc, PwClientOnly | PwRenderFullContent) || BlitFromScreen(window, memoryDc, width, height);
            if (!captured) return null;

            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height,  // negative: top-down rows
                Planes = 1,
                BitCount = 32,
            };

            var pixels = new byte[width * height * 4];
            return GetDIBits(memoryDc, bitmap, 0, (uint)height, pixels, ref header, DibRgbColors) == height ? pixels : null;
        }
        finally
        {
            SelectObject(memoryDc, previous);
            DeleteObject(bitmap);
            DeleteDC(memoryDc);
            ReleaseDC(window, windowDc);
        }
    }

    private static bool BlitFromScreen(IntPtr window, IntPtr memoryDc, int width, int height)
    {
        var origin = new Point();
        if (!ClientToScreen(window, ref origin)) return false;

        var screenDc = GetDC(IntPtr.Zero);
        try
        {
            return BitBlt(memoryDc, 0, 0, width, height, screenDc, origin.X, origin.Y, SrcCopy);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
