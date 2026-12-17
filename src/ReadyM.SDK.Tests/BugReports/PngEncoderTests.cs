using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using ReadyM.SDK.Client.BugReports.Screenshots;

using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

public sealed class PngEncoderTests
{
    // 3x2 BGRA, top-down: every pixel distinct, alpha deliberately not 255 to prove it is dropped.
    private static readonly byte[] Bgra =
    [
        0x01, 0x02, 0x03, 0x10,  0x11, 0x12, 0x13, 0x20,  0x21, 0x22, 0x23, 0x30,
        0x31, 0x32, 0x33, 0x40,  0x41, 0x42, 0x43, 0x50,  0xF1, 0xF2, 0xF3, 0x60,
    ];

    [Fact]
    public void WritesTheSignatureAndThenIhdrIdatIendInOrder()
    {
        var chunks = Chunks(PngEncoder.Encode(Bgra, 3, 2));

        Assert.Equal(["IHDR", "IDAT", "IEND"], chunks.Select(c => c.Type));
    }

    [Fact]
    public void IhdrSaysEightBitRgbWithNoInterlace()
    {
        var ihdr = Chunks(PngEncoder.Encode(Bgra, 3, 2))[0].Data;

        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(0)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(4)));
        Assert.Equal(new byte[] { 8, 2, 0, 0, 0 }, ihdr[8..13]);
    }

    [Fact]
    public void EveryChunkCarriesAValidCrc()
    {
        var png = PngEncoder.Encode(Bgra, 3, 2);
        var offset = 8;

        while (offset < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
            var typeAndData = png.AsSpan(offset + 4, 4 + length);
            var stored = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length));

            Assert.Equal(Crc32.HashToUInt32(typeAndData), stored);
            offset += 12 + length;
        }

        Assert.Equal(png.Length, offset);
    }

    [Fact]
    public void PixelsAreRgbRowsEachBehindAFilterByteOfZero()
    {
        var idat = Chunks(PngEncoder.Encode(Bgra, 3, 2))[1].Data;

        using var zlib = new ZLibStream(new MemoryStream(idat), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);

        Assert.Equal(new byte[]
        {
            0, 0x03, 0x02, 0x01,  0x13, 0x12, 0x11,  0x23, 0x22, 0x21,
            0, 0x33, 0x32, 0x31,  0x43, 0x42, 0x41,  0xF3, 0xF2, 0xF1,
        }, raw.ToArray());
    }

    [Fact]
    public void IdatEndsWithTheAdler32OfTheRawScanlines()
    {
        var idat = Chunks(PngEncoder.Encode(Bgra, 3, 2))[1].Data;
        byte[] raw =
        [
            0, 0x03, 0x02, 0x01, 0x13, 0x12, 0x11, 0x23, 0x22, 0x21,
            0, 0x33, 0x32, 0x31, 0x43, 0x42, 0x41, 0xF3, 0xF2, 0xF1,
        ];

        Assert.Equal(new byte[] { 0x78, 0x9C }, idat[..2]);
        Assert.Equal(Adler32(raw), BinaryPrimitives.ReadUInt32BigEndian(idat.AsSpan(idat.Length - 4)));
    }

    [Fact]
    public void AnImageOfTheWrongSizeIsRefused()
        => Assert.Throws<ArgumentException>(() => PngEncoder.Encode(Bgra, 3, 3));

    private static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        return (b << 16) | a;
    }

    private static List<(string Type, byte[] Data)> Chunks(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);

        var chunks = new List<(string, byte[])>();
        for (var offset = 8; offset < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
            var type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
            chunks.Add((type, png.AsSpan(offset + 8, length).ToArray()));
            offset += 12 + length;
        }

        return chunks;
    }
}
