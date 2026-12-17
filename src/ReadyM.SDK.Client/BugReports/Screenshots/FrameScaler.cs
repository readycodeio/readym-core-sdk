namespace ReadyM.SDK.Client.BugReports.Screenshots;

/// <summary>
/// Shrinks a captured frame before it is encoded. A 4K frame as a PNG is tens of megabytes, more than a report may
/// carry and more than a bug report needs to show.
/// </summary>
internal static class FrameScaler
{
    /// <summary>A frame is shrunk until it has no more pixels than this, a full HD frame.</summary>
    public const int MaxPixels = 1920 * 1080;

    /// <returns>The smallest whole factor that brings the frame down to <see cref="MaxPixels"/>.</returns>
    public static int FactorFor(int width, int height)
    {
        var factor = 1;
        while ((long)(width / factor) * (height / factor) > MaxPixels) factor++;
        return factor;
    }

    /// <summary>
    /// Shrinks a top-down BGRA frame by a whole factor, each pixel the average of its block. Columns and rows that do
    /// not fill a block are left out; a frame smaller than the factor keeps one pixel.
    /// </summary>
    public static byte[] Shrink(byte[] bgra, int width, int height, int factor, out int newWidth, out int newHeight)
    {
        newWidth = width;
        newHeight = height;
        if (factor <= 1) return bgra;

        newWidth = Math.Max(1, width / factor);
        newHeight = Math.Max(1, height / factor);
        var blockWidth = Math.Min(factor, width);
        var blockHeight = Math.Min(factor, height);
        var count = blockWidth * blockHeight;
        var shrunk = new byte[newWidth * newHeight * 4];

        for (var y = 0; y < newHeight; y++)
        {
            for (var x = 0; x < newWidth; x++)
            {
                int b = 0, g = 0, r = 0, a = 0;
                for (var dy = 0; dy < blockHeight; dy++)
                {
                    var source = ((y * factor + dy) * width + x * factor) * 4;
                    for (var dx = 0; dx < blockWidth; dx++, source += 4)
                    {
                        b += bgra[source];
                        g += bgra[source + 1];
                        r += bgra[source + 2];
                        a += bgra[source + 3];
                    }
                }

                var target = (y * newWidth + x) * 4;
                shrunk[target] = (byte)(b / count);
                shrunk[target + 1] = (byte)(g / count);
                shrunk[target + 2] = (byte)(r / count);
                shrunk[target + 3] = (byte)(a / count);
            }
        }

        return shrunk;
    }
}
