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
}
