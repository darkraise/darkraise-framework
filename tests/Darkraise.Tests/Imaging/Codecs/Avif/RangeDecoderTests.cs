using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The range decoder against libaom's encoder: every entenc vector's bytes decode back to the symbols, bits and
// literals written, and leave the CDFs as libaom's writer left them.
public sealed class RangeDecoderTests
{
    public static TheoryData<int> EntencCases => Av1Vectors.Indexes("entenc");

    [Theory]
    [MemberData(nameof(EntencCases))]
    public void Decodes_libaom_symbol_streams(int index)
    {
        JsonElement vector = Av1Vectors.Load("entenc")[index];
        JsonElement input = vector.GetProperty("in");
        ushort[][] cdfs = Cdfs(input.GetProperty("cdfs"));
        byte[] data = Convert.FromHexString(vector.GetProperty("out").GetString()!);
        var decoder = new RangeDecoder(data, 0, data.Length) { AllowUpdateCdf = input.GetProperty("adapt").GetInt32() == 1 };
        foreach (JsonElement op in input.GetProperty("ops").EnumerateArray())
        {
            int[] o = [.. op.EnumerateArray().Select(v => v.GetInt32())];
            switch (o[0])
            {
                case 0:
                    Assert.Equal(o[2], decoder.ReadSymbol(cdfs[o[1]], cdfs[o[1]].Length - 1));
                    break;
                case 1:
                    Assert.Equal(o[1] != 0, decoder.ReadBool(128));
                    break;
                default:
                    Assert.Equal(o[1], decoder.ReadLiteral(o[2]));
                    break;
            }
        }

        Assert.False(decoder.HasOverflowed);
        ushort[][] expected = Cdfs(vector.GetProperty("cdfs"));
        Assert.Equal(expected.Length, cdfs.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], cdfs[i]);
    }

    [Fact]
    public void Decodes_what_the_encoder_writes_at_every_probability()
    {
        var random = new Random(20261216);
        var bits = new List<(bool Bit, int Probability)>();
        var encoder = new RangeEncoder();
        for (int i = 0; i < 4000; i++)
        {
            int probability = random.Next(1, 256);
            bool bit = random.Next(256) >= probability;
            bits.Add((bit, probability));
            encoder.WriteBool(bit, probability);
        }

        byte[] data = encoder.Finish();
        var decoder = new RangeDecoder(data, 0, data.Length);
        foreach ((bool bit, int probability) in bits)
            Assert.Equal(bit, decoder.ReadBool(probability));
        Assert.False(decoder.HasOverflowed);
    }

    [Fact]
    public void Reads_past_the_data_as_zeros_and_reports_the_overflow()
    {
        byte[] data = [0x00, 0x12, 0x34, 0x00];
        var decoder = new RangeDecoder(data, 1, 2);
        for (int i = 0; i < 64; i++)
            _ = decoder.ReadBit();
        Assert.True(decoder.HasOverflowed);
        Assert.Throws<ArgumentOutOfRangeException>(() => new RangeDecoder(data, 2, 3));
    }

    private static ushort[][] Cdfs(JsonElement cdfs) =>
        [.. cdfs.EnumerateArray().Select(c => c.EnumerateArray().Select(v => (ushort)v.GetInt32()).ToArray())];
}
