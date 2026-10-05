using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Adjustments;

public sealed class LutAdjustmentTests
{
    private static byte[] Apply(AdjustmentParameters p, byte b, byte g, byte r, byte a)
    {
        var c = CompiledAdjustment.Compile(p, PixelDepth.Unorm8);
        var dst = new byte[4];
        c.ProcessRow(new byte[] { b, g, r, a }, dst);
        return dst;
    }

    [Fact]
    public void Invert_Is255MinusValue_AlphaUntouched()
    {
        var o = Apply(new InvertParameters(), 10, 20, 30, 128);
        Assert.Equal(new byte[] { 245, 235, 225, 128 }, o);
    }

    [Fact]
    public void Levels_IdentityChannel_IsPassThrough()
    {
        var id = new LevelsParameters(new LevelsChannel(0, 1, 1, 0, 1), null, null, null);
        Assert.Equal(new byte[] { 40, 80, 120, 255 }, Apply(id, 40, 80, 120, 255));
    }

    [Fact]
    public void Levels_BlackPointRaise_ClipsLowsToZero()
    {
        var lift = new LevelsParameters(new LevelsChannel(0.25, 1, 1, 0, 1), null, null, null);
        Assert.Equal(0, Apply(lift, 50, 50, 50, 255)[0]); // 50/255 ≈ 0.196 < 0.25 → 0
    }

    [Fact]
    public void Curves_16BitLutIsFullSize_NoBanding()
    {
        var curve = new CurvesParameters(
            new CurveDefinition(ImmutableArray.Create(new PointD(0, 0), new PointD(1, 1))),
            null,
            null,
            null
        );
        var c = (LutAdjustment)CompiledAdjustment.Compile(curve, PixelDepth.Unorm16);
        Assert.Equal(65_536, c.LutR.Length); // full-size LUT at 16-bit (doc 03)
    }

    [Fact]
    public void Curves_ExtrapolationHoldsEndpointFlat_LikePhotoshop()
    {
        var curve = new CurvesParameters(
            new CurveDefinition(ImmutableArray.Create(new PointD(0.2, 0.3), new PointD(0.8, 0.7))),
            null,
            null,
            null
        );
        Assert.Equal(77, Apply(curve, 0, 0, 0, 255)[0]);
        Assert.Equal(179, Apply(curve, 255, 255, 255, 255)[0]);
    }

    [Fact]
    public void Curves_KnotPassThrough_MatchesControlPointValue()
    {
        var curve = new CurvesParameters(
            new CurveDefinition(
                ImmutableArray.Create(new PointD(0, 0), new PointD(0.2, 0.6), new PointD(1, 1))
            ),
            null,
            null,
            null
        );
        var o = Apply(curve, 51, 51, 51, 255);
        Assert.InRange(o[0], (byte)153, (byte)154);
    }

    [Fact]
    public void Invert_16Bit_ProcessRow_TransformsViaMemoryMarshalPath()
    {
        var c = CompiledAdjustment.Compile(new InvertParameters(), PixelDepth.Unorm16);
        var src = new byte[8];
        var srcU = MemoryMarshal.Cast<byte, ushort>(src.AsSpan());
        srcU[0] = 1000; // B
        srcU[1] = 2000; // G
        srcU[2] = 3000; // R
        srcU[3] = 60000; // A
        var dst = new byte[8];
        c.ProcessRow(src, dst);
        var dstU = MemoryMarshal.Cast<byte, ushort>(dst);
        Assert.Equal(64535, dstU[0]);
        Assert.Equal(63535, dstU[1]);
        Assert.Equal(62535, dstU[2]);
        Assert.Equal(60000, dstU[3]); // alpha untouched
    }
}
