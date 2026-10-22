using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class ColorRowsTransferTests
{
    private static float[] Inputs(int tableSize)
    {
        var values = new List<float>();
        for (int c = 0; c <= 65535; c++)
            values.Add(c / 65535f);
        for (int c = 0; c <= 255; c++)
            values.Add(c / 255f);
        for (int k = 0; k <= tableSize; k++)
        {
            float v = k / (float)tableSize;
            values.AddRange([v, MathF.BitDecrement(v), MathF.BitIncrement(v)]);
        }
        values.AddRange(ColorRowsTests.Specials);
        var rng = new Random(38);
        for (int k = 0; k < 4000; k++)
            values.Add((float)(rng.NextDouble() * 1.6 - 0.3));
        return [.. values];
    }

    [Fact]
    public void Decode_MirrorsSrgbTransferDecode()
    {
        var inputs = Inputs(SrgbTransfer.DecodeSize);
        var actual = ColorRowsTests.Lanewise(inputs, ColorRows.Decode);
        ColorRowsTests.SameBits(inputs, [.. inputs.Select(SrgbTransfer.Decode)], actual, "Decode");
    }

    [Fact]
    public void Encode_MirrorsSrgbTransferEncode()
    {
        var inputs = Inputs(SrgbTransfer.EncodeSize);
        var actual = ColorRowsTests.Lanewise(inputs, ColorRows.Encode);
        ColorRowsTests.SameBits(inputs, [.. inputs.Select(SrgbTransfer.Encode)], actual, "Encode");
    }

    [Fact]
    public void LanesAtOrAboveOne_TakeTheExactCurve_BesideTabledLanes()
    {
        float[] lanes = [0.5f, 1f, 1.5f, -0.25f, 3f, 0.001f, 1f, MathF.BitIncrement(1f)];
        var encoded = ColorRowsTests.Lanewise(lanes, ColorRows.Encode);
        var decoded = ColorRowsTests.Lanewise(lanes, ColorRows.Decode);
        for (int k = 0; k < lanes.Length; k++)
        {
            if (lanes[k] < 1f)
                continue;
            Assert.Equal(ColorRowsTests.Bits(Srgb.Encode(lanes[k])), ColorRowsTests.Bits(encoded[k]));
            Assert.Equal(ColorRowsTests.Bits(Srgb.Decode(lanes[k])), ColorRowsTests.Bits(decoded[k]));
        }
    }
}
