using ReadyM.SDK.Client.BugReports.Screenshots;

using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

public sealed class FrameScalerTests
{
    [Theory]
    [InlineData(1920, 1080, 1)]
    [InlineData(1280, 720, 1)]
    [InlineData(2560, 1440, 2)]
    [InlineData(3840, 2160, 2)]
    [InlineData(5120, 2880, 3)]
    [InlineData(7680, 4320, 4)]
    public void AFrameIsShrunkByTheSmallestWholeFactorThatFitsAFullHdFrame(int width, int height, int expected)
        => Assert.Equal(expected, FrameScaler.FactorFor(width, height));

    [Fact]
    public void AFactorOfOneIsTheFrameItself()
    {
        byte[] frame = [1, 2, 3, 4, 5, 6, 7, 8];

        var shrunk = FrameScaler.Shrink(frame, 2, 1, 1, out var width, out var height);

        Assert.Same(frame, shrunk);
        Assert.Equal((2, 1), (width, height));
    }

    [Fact]
    public void EachPixelIsTheAverageOfItsBlock()
    {
        // 4x2 BGRA: the left 2x2 block averages to (10, 20, 30, 40), the right one to (100, 110, 120, 130).
        byte[] frame =
        [
            0, 10, 20, 30,     20, 30, 40, 50,     90, 100, 110, 120,   110, 120, 130, 140,
            10, 20, 30, 40,    10, 20, 30, 40,     100, 110, 120, 130,  100, 110, 120, 130,
        ];

        var shrunk = FrameScaler.Shrink(frame, 4, 2, 2, out var width, out var height);

        Assert.Equal((2, 1), (width, height));
        Assert.Equal([10, 20, 30, 40, 100, 110, 120, 130], shrunk);
    }

    [Fact]
    public void ColumnsAndRowsThatDoNotFillABlockAreLeftOut()
    {
        var frame = new byte[5 * 3 * 4];

        var shrunk = FrameScaler.Shrink(frame, 5, 3, 2, out var width, out var height);

        Assert.Equal((2, 1), (width, height));
        Assert.Equal(2 * 1 * 4, shrunk.Length);
    }

    [Fact]
    public void AFrameSmallerThanTheFactorKeepsOnePixel()
    {
        var shrunk = FrameScaler.Shrink(new byte[1 * 1 * 4], 1, 1, 4, out var width, out var height);

        Assert.Equal((1, 1), (width, height));
        Assert.Equal(4, shrunk.Length);
    }
}
