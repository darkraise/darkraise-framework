using System.Buffers;
using Darkraise.IO.Compression;
using Xunit;

namespace Darkraise.Tests.IO.Compression;

public sealed class BoolCoderTests
{
    [Fact]
    public void Round_trips_random_bits_at_random_probabilities()
    {
        var random = new Random(5);
        for (int run = 0; run < 100; run++)
        {
            int count = random.Next(1, 5001);
            var items = new (bool Literal, uint Value, int Width)[count];
            for (int i = 0; i < count; i++)
            {
                if (random.Next(8) == 0)
                {
                    int width = random.Next(1, 17);
                    items[i] = (true, (uint)random.Next(0, 1 << width), width);
                }
                else
                {
                    items[i] = (false, (uint)random.Next(2), random.Next(1, 256));
                }
            }

            var output = new ArrayBufferWriter<byte>();
            var encoder = new BoolEncoder(output);
            foreach (var (literal, value, width) in items)
            {
                if (literal)
                    encoder.WriteLiteral(value, width);
                else
                    encoder.WriteBool(value == 1, width);
            }
            encoder.Flush();

            var decoder = new BoolDecoder(output.WrittenSpan);
            foreach (var (literal, value, width) in items)
            {
                if (literal)
                    Assert.Equal(value, decoder.ReadLiteral(width));
                else
                    Assert.Equal(value == 1, decoder.ReadBool(width));
            }
            Assert.False(decoder.Overrun);
        }
    }

    // RFC 6386 prints no bit-level vector for the boolean coder alone (§7 and the §20 sources), so this vector is traced
    // from §7.3's bool_encoder listing. State after each pair (range, bottom, bit_count):
    //   (0,128) 128 0x0000 24 | (1,128) 128 0x0080 23 | (1,10)  246 0x010A 22 | (0,250) 240 0x010A 22
    //   (1,1)   239 0x010B 22 | (0,255) 238 0x010B 22 | (1,200) 208 0x0714 20 | (0,60)  196 0x1C50 18
    // No byte is output before flush_bool_encoder, which writes the four bytes below.
    [Fact]
    public void Matches_a_hand_traced_RFC6386_vector()
    {
        (bool Bit, int Probability)[] pairs =
        [
            (false, 128),
            (true, 128),
            (true, 10),
            (false, 250),
            (true, 1),
            (false, 255),
            (true, 200),
            (false, 60),
        ];

        var output = new ArrayBufferWriter<byte>();
        var encoder = new BoolEncoder(output);
        foreach (var (bit, probability) in pairs)
            encoder.WriteBool(bit, probability);
        encoder.Flush();

        Assert.Equal([0x71, 0x40, 0x00, 0x00], output.WrittenSpan.ToArray());

        var decoder = new BoolDecoder(output.WrittenSpan);
        foreach (var (bit, probability) in pairs)
            Assert.Equal(bit, decoder.ReadBool(probability));
    }

    [Fact]
    public void Encoder_refuses_use_after_flush()
    {
        var encoder = new BoolEncoder(new ArrayBufferWriter<byte>());
        encoder.WriteBool(true, 128);
        encoder.Flush();
        Assert.Throws<InvalidOperationException>(() => encoder.WriteBool(true, 128));
        Assert.Throws<InvalidOperationException>(() => encoder.WriteLiteral(1, 1));
        Assert.Throws<InvalidOperationException>(encoder.Flush);
    }

    [Fact]
    public void Exhausted_input_reads_zeros()
    {
        var empty = new BoolDecoder([]);
        for (int i = 0; i < 1000; i++)
            Assert.False(empty.ReadBool(128));
        Assert.True(empty.Overrun);

        byte[] twoBytes = [0x12, 0x34];
        var shortInput = new BoolDecoder(twoBytes);
        for (int i = 0; i < 1000; i++)
            shortInput.ReadBool(128);
        Assert.True(shortInput.Overrun);
    }
}
