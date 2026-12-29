using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Extensions;

namespace ReadyM.SDK.Tests.Client;

/// <summary>Strings are read as the connection's own writer writes them, and anything else is refused without an exception.</summary>
public class StringSerializationTests
{
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("\u017c\u00f3\u0142w \U0001F600")]
    [InlineData("a real \uFFFD in it")]
    public void A_string_is_read_as_it_was_written(string? text)
    {
        var writer = new NetDataWriter();
        writer.Put(text);
        writer.Put((byte)42);
        var bytes = writer.CopyData();

        var reader = new NetDataReader(bytes);
        Assert.True(reader.TryReadString(out var read));
        Assert.Equal(text ?? string.Empty, read);
        Assert.Equal(42, reader.GetByte());

        for (var length = 0; length < bytes.Length - 1; length++)
            Assert.False(new NetDataReader(bytes[..length]).TryReadString(out _));
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { 0x61, 0x80 })]
    [InlineData(new byte[] { 0xF0, 0x9F, 0x98 })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    public void Bytes_that_are_not_text_are_refused_and_read_past(byte[] text)
    {
        var reader = new NetDataReader([(byte)(text.Length + 1), 0, .. text, 42]);

        Assert.False(reader.TryReadString(out _));
        Assert.Equal(42, reader.GetByte());
    }
}
