using System.IO.Compression;
using System.Text;

namespace ReadyM.SDK.Client.BugReports.Screenshots;

/// <summary>Encodes top-down 32-bit BGRA pixels as an 8-bit RGB PNG.</summary>
/// <remarks>The zlib wrapper and the checksums are written here because netstandard2.0 has a raw deflater only.</remarks>
internal static class PngEncoder
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(byte[] bgra, int width, int height)
    {
        if (bgra is null) throw new ArgumentNullException(nameof(bgra));
        if (width < 1 || height < 1 || bgra.Length != (long)width * height * 4)
            throw new ArgumentException($"Expected {width}x{height} BGRA pixels ({(long)width * height * 4} bytes), got {bgra.Length}.", nameof(bgra));

        using var png = new MemoryStream();
        png.Write(Signature, 0, Signature.Length);

        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)width);
        WriteBigEndian(header, 4, (uint)height);
        header[8] = 8;  // bit depth
        header[9] = 2;  // colour type: RGB
        WriteChunk(png, "IHDR", header);

        WriteChunk(png, "IDAT", Zlib(Scanlines(bgra, width, height)));
        WriteChunk(png, "IEND", []);

        return png.ToArray();
    }

    /// <summary>Each row as filter type 0 (none) followed by its RGB bytes.</summary>
    private static byte[] Scanlines(byte[] bgra, int width, int height)
    {
        var rowLength = 1 + width * 3;
        var raw = new byte[rowLength * height];

        for (var y = 0; y < height; y++)
        {
            var source = y * width * 4;
            var target = y * rowLength + 1;
            for (var x = 0; x < width; x++, source += 4, target += 3)
            {
                raw[target] = bgra[source + 2];
                raw[target + 1] = bgra[source + 1];
                raw[target + 2] = bgra[source];
            }
        }

        return raw;
    }

    private static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78);  // deflate, 32K window
        output.WriteByte(0x9C);  // default compression; 0x789C is a multiple of 31 as the header check requires

        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
            deflate.Write(data, 0, data.Length);

        var adler = new byte[4];
        WriteBigEndian(adler, 0, Adler32(data));
        output.Write(adler, 0, adler.Length);

        return output.ToArray();
    }

    private static void WriteChunk(Stream png, string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var buffer = new byte[4];

        WriteBigEndian(buffer, 0, (uint)data.Length);
        png.Write(buffer, 0, 4);
        png.Write(typeBytes, 0, 4);
        png.Write(data, 0, data.Length);

        var crc = Crc32(Crc32(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        WriteBigEndian(buffer, 0, crc);
        png.Write(buffer, 0, 4);
    }

    private static uint Crc32(uint crc, byte[] data)
    {
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

        return crc;
    }

    private static uint Adler32(byte[] data)
    {
        const uint Modulus = 65521;
        uint a = 1, b = 0;

        foreach (var value in data)
        {
            a = (a + value) % Modulus;
            b = (b + a) % Modulus;
        }

        return (b << 16) | a;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }

        return table;
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}
