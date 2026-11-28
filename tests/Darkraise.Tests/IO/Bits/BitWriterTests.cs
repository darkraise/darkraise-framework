using System.Buffers;
using Darkraise.IO.Bits;
using Xunit;

namespace Darkraise.Tests.IO.Bits;

public sealed class BitWriterTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Writers_round_trip_with_readers(bool msbFirst)
    {
        var random = new Random(2);
        for (int sequence = 0; sequence < 200; sequence++)
        {
            var fields = new (uint Value, int Width)[random.Next(0, 80)];
            for (int i = 0; i < fields.Length; i++)
            {
                int width = random.Next(0, 33);
                uint value = (uint)random.NextInt64(0, 1L << 32) & (uint)((1UL << width) - 1);
                fields[i] = (value, width);
            }

            var output = new ArrayBufferWriter<byte>();
            if (msbFirst)
            {
                var writer = new MsbBitWriter(output);
                foreach (var (value, width) in fields)
                    writer.Write(value, width);
                writer.PadToByte(false);
                writer.Flush();

                var reader = new MsbBitReader(output.WrittenSpan);
                foreach (var (value, width) in fields)
                    Assert.Equal(value, reader.Read(width));
                Assert.Equal(0, reader.OverrunBits);
                Assert.True(reader.BitsRemaining < 8);
            }
            else
            {
                var writer = new LsbBitWriter(output);
                foreach (var (value, width) in fields)
                    writer.Write(value, width);
                writer.PadToByte(false);
                writer.Flush();

                var reader = new LsbBitReader(output.WrittenSpan);
                foreach (var (value, width) in fields)
                    Assert.Equal(value, reader.Read(width));
                Assert.Equal(0, reader.OverrunBits);
                Assert.True(reader.BitsRemaining < 8);
            }
        }
    }

    [Fact]
    public void Flushing_with_pending_bits_is_refused()
    {
        var msb = new MsbBitWriter(new ArrayBufferWriter<byte>());
        msb.Write(1, 3);
        Assert.Contains(
            "Pad to a byte boundary",
            Assert.Throws<InvalidOperationException>(msb.Flush).Message,
            StringComparison.Ordinal
        );
        var lsb = new LsbBitWriter(new ArrayBufferWriter<byte>());
        lsb.Write(1, 3);
        Assert.Contains(
            "Pad to a byte boundary",
            Assert.Throws<InvalidOperationException>(lsb.Flush).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Jpeg_mode_stuffs_and_pads_with_ones()
    {
        var stuffed = new ArrayBufferWriter<byte>();
        var jpeg = new MsbBitWriter(stuffed, ByteStuffing.Jpeg);
        jpeg.Write(0xFF, 8);
        jpeg.Write(0b101, 3);
        jpeg.PadToByte(true);
        jpeg.Flush();

        Assert.Equal([0xFF, 0x00, 0xBF], stuffed.WrittenSpan.ToArray());

        var plain = new ArrayBufferWriter<byte>();
        var none = new MsbBitWriter(plain);
        none.Write(0xFF, 8);
        none.Write(0b101, 3);
        none.PadToByte(true);
        none.Flush();

        Assert.Equal([0xFF, 0xBF], plain.WrittenSpan.ToArray());
    }
}
