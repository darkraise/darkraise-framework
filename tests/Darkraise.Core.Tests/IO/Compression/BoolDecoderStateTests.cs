using Darkraise.IO.Compression;

namespace Darkraise.Tests.IO.Compression;

public sealed class BoolDecoderStateTests
{
    [Fact]
    public void Resumed_decoder_continues_identically()
    {
        var rng = new Random(9);
        var data = new byte[4096];
        rng.NextBytes(data);
        int[] probabilities = [.. Enumerable.Range(0, 3000).Select(_ => rng.Next(256))];

        var whole = new BoolDecoder(data);
        var expected = new bool[3000];
        for (int i = 0; i < expected.Length; i++)
            expected[i] = whole.ReadBool(probabilities[i]);

        var first = new BoolDecoder(data);
        var actual = new bool[3000];
        for (int i = 0; i < 1000; i++)
            actual[i] = first.ReadBool(probabilities[i]);
        BoolDecoderState state = first.Save();
        var resumed = new BoolDecoder(data, state);
        Assert.Equal(first.BitsConsumed, resumed.BitsConsumed);
        for (int i = 1000; i < actual.Length; i++)
            actual[i] = resumed.ReadBool(probabilities[i]);

        Assert.Equal(expected, actual);
        Assert.Equal(whole.BitsConsumed, resumed.BitsConsumed);
        Assert.Equal(whole.Overrun, resumed.Overrun);
    }

    [Fact]
    public void BitsConsumed_counts_shifted_bits()
    {
        // Zero data: the first bool at probability 128 leaves range 128 (no shift); every later one halves it to 64
        // and shifts once.
        var zeros = new BoolDecoder(new byte[16]);
        Assert.Equal(0, zeros.BitsConsumed);
        Assert.Equal(0u, zeros.ReadLiteral(8));
        Assert.Equal(7, zeros.BitsConsumed);
        Assert.Equal(0u, zeros.ReadLiteral(8));
        Assert.Equal(15, zeros.BitsConsumed);

        // 0xFF data: value 0xffff passes split 128 (big split 0x8000), so the bool is 1 and range 255 - 128 = 127
        // shifts once to 254; the next bool's split is 1 + (253 x 128 >> 8) = 127, the bool is 1 again and range
        // 127 shifts once more.
        var ones = new BoolDecoder([0xff, 0xff, 0xff, 0xff]);
        Assert.True(ones.ReadBool(128));
        Assert.Equal(1, ones.BitsConsumed);
        Assert.True(ones.ReadBool(128));
        Assert.Equal(2, ones.BitsConsumed);
    }

    [Fact]
    public void A_value_over_the_range_wraps_as_the_rfc_has_it()
    {
        // No encoder writes a first byte of 0xFF. The value then grows past the range; the RFC's decoder keeps 32 bits.
        var random = new Random(4);
        byte[] data = new byte[200];
        for (int trial = 0; trial < 200; trial++)
        {
            random.NextBytes(data);
            data[0] = 0xFF;
            uint value = ((uint)data[0] << 8) | data[1];
            uint range = 255;
            int next = 2,
                shifts = 0;
            var decoder = new BoolDecoder(data);
            for (int i = 0; i < 400; i++)
            {
                int probability = random.Next(256);
                uint split = 1 + (((range - 1) * (uint)probability) >> 8);
                bool expected = value >= split << 8;
                if (expected)
                {
                    range -= split;
                    value -= split << 8;
                }
                else
                {
                    range = split;
                }
                while (range < 128)
                {
                    range <<= 1;
                    value <<= 1;
                    if (++shifts % 8 == 0)
                        value |= next < data.Length ? data[next++] : 0u;
                }
                if (i % 50 == 0)
                    decoder = new BoolDecoder(data, decoder.Save());
                Assert.Equal(expected, decoder.ReadBool(probability));
            }
        }
    }
}
