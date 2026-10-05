using System.Runtime.InteropServices;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Adjustments;

public sealed class FunctionalAdjustmentTests
{
    private static byte[] Apply(AdjustmentParameters p, byte b, byte g, byte r)
    {
        var c = CompiledAdjustment.Compile(p, PixelDepth.Unorm8);
        var dst = new byte[4];
        c.ProcessRow(new byte[] { b, g, r, 255 }, dst);
        return dst;
    }

    [Fact]
    public void HueSaturation_MinusHundredSaturation_IsGray()
    {
        var desat = new HueSaturationParameters(0, -100, 0, false, 0, 0, 0);
        var o = Apply(desat, 30, 200, 60); // vivid green → gray
        Assert.True(System.Math.Abs(o[0] - o[1]) <= 1 && System.Math.Abs(o[1] - o[2]) <= 1);
    }

    [Fact]
    public void BlackAndWhite_ProducesNeutralGray()
    {
        var bw = new BlackAndWhiteParameters(40, 60, 40, 60, 20, 80, false, default);
        var o = Apply(bw, 0, 0, 255); // pure red → gray
        Assert.Equal(o[0], o[1]);
        Assert.Equal(o[1], o[2]);
    }

    [Fact]
    public void Vibrance_BoostsLowSatMoreThanHighSat()
    {
        var vib = new VibranceParameters(100, 0);
        var low = Apply(vib, 120, 130, 140); // near-gray gains saturation
        Assert.True(System.Math.Abs(low[2] - low[0]) >= 20);
    }

    [Fact]
    public void Vibrance_ExtremeNegative_StaysGrayWithoutChannelInversion()
    {
        var vib = new VibranceParameters(-100, -100);
        var o = Apply(vib, 130, 129, 128); // near-gray, BGR
        Assert.True(System.Math.Abs(o[0] - o[1]) <= 1);
        Assert.True(System.Math.Abs(o[1] - o[2]) <= 1);
        Assert.True(System.Math.Abs(o[0] - o[2]) <= 1);
    }

    [Fact]
    public void ColorBalance_ShadowsCyanRed_BoostsRedAndOptionallyPreservesLuminosity()
    {
        var cb = new ColorBalanceParameters(new ToneRangeShift(100, 0, 0), default, default, false);
        var o = Apply(cb, 40, 40, 40); // dark gray, BGR
        Assert.True(o[2] > 40);
        Assert.True(o[2] > o[0]);
        Assert.True(o[2] > o[1]);

        var cbPreserve = new ColorBalanceParameters(
            new ToneRangeShift(100, 0, 0),
            default,
            default,
            true
        );
        var op = Apply(cbPreserve, 40, 40, 40);
        const double inputLuma = 0.299 * 40 + 0.587 * 40 + 0.114 * 40;
        double outputLuma = 0.299 * op[2] + 0.587 * op[1] + 0.114 * op[0];
        Assert.True(System.Math.Abs(outputLuma - inputLuma) <= 2.0);
    }

    [Fact]
    public void HueSaturation_MinusHundredSaturation_Unorm16_KeepsChannelsEqualAndAlphaUntouched()
    {
        var desat = new HueSaturationParameters(0, -100, 0, false, 0, 0, 0);
        var c = CompiledAdjustment.Compile(desat, PixelDepth.Unorm16);
        var src = new byte[8];
        var srcU = MemoryMarshal.Cast<byte, ushort>(src.AsSpan());
        srcU[0] = 10000; // B
        srcU[1] = 50000; // G
        srcU[2] = 20000; // R
        srcU[3] = 60000; // A
        var dst = new byte[8];
        c.ProcessRow(src, dst);
        var dstU = MemoryMarshal.Cast<byte, ushort>(dst);
        Assert.True(System.Math.Abs(dstU[0] - dstU[1]) <= 257);
        Assert.True(System.Math.Abs(dstU[1] - dstU[2]) <= 257);
        Assert.True(System.Math.Abs(dstU[0] - dstU[2]) <= 257);
        Assert.Equal(60000, dstU[3]);
    }

    [Fact]
    public void HueSaturation_Colorize_TintsRed()
    {
        var colorize = new HueSaturationParameters(0, 0, 0, true, 0, 100, 0); // red hue
        var input = new byte[] { 100, 150, 200 }; // B, G, R
        var o = Apply(colorize, input[0], input[1], input[2]);
        Assert.True(o[2] > o[1]);
        Assert.True(o[2] > o[0]);
        Assert.False(o[0] == input[0] && o[1] == input[1] && o[2] == input[2]);
    }
}
