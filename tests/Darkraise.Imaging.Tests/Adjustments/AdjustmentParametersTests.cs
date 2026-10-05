using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Adjustments;

public sealed class AdjustmentParametersTests
{
    [Fact]
    public void Curves_NonIncreasingX_ThrowsWithRange()
    {
        var bad = new CurvesParameters(
            new CurveDefinition(ImmutableArray.Create(new PointD(0.5, 0), new PointD(0.2, 1))),
            null,
            null,
            null
        );
        var ex = Assert.Throws<AdjustmentParameterException>(bad.Validate);
        Assert.Contains("increasing", ex.Message, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Levels_GammaOutOfRange_Throws()
    {
        var bad = new LevelsParameters(new LevelsChannel(0, 1, 20.0, 0, 1), null, null, null);
        Assert.Throws<AdjustmentParameterException>(bad.Validate);
    }

    [Fact]
    public void Levels_ValidDefault_DoesNotThrow() =>
        new LevelsParameters(new LevelsChannel(0, 1, 1, 0, 1), null, null, null).Validate();

    // The colorize triple reaches HslToRgb and is persisted to .dfp, so it needs the same NaN/range
    // rejection the master triple gets. NaN is the sharp case: Range is the only thing that rejects it,
    // and HslMath.Hue wraps t exactly once, so an out-of-band hue silently returns p rather than throwing.
    [Theory]
    [InlineData(double.NaN, 25, 0)] // hue NaN
    [InlineData(0, double.NaN, 0)] // saturation NaN
    [InlineData(0, 25, double.NaN)] // lightness NaN
    [InlineData(-1, 25, 0)] // hue below 0
    [InlineData(361, 25, 0)] // hue above 360
    [InlineData(0, -1, 0)] // saturation below 0
    [InlineData(0, 101, 0)] // saturation above 100
    [InlineData(0, 25, -101)] // lightness below -100
    [InlineData(0, 25, 101)] // lightness above 100
    public void HueSaturation_ColorizeOutOfRange_Throws(double hue, double sat, double lightness)
    {
        var bad = new HueSaturationParameters(0, 0, 0, true, hue, sat, lightness);
        Assert.Throws<AdjustmentParameterException>(bad.Validate);
    }

    [Fact]
    public void HueSaturation_ColorizeAtBounds_DoesNotThrow()
    {
        new HueSaturationParameters(0, 0, 0, true, 0, 0, -100).Validate();
        new HueSaturationParameters(0, 0, 0, true, 360, 100, 100).Validate();
    }

    // The colorize fields are validated whether or not the flag is set: they are persisted either way,
    // so a document carrying NaN behind a false flag would still fail to serialize.
    [Fact]
    public void HueSaturation_ColorizeDisabled_StillRejectsBadColorizeValues() =>
        Assert.Throws<AdjustmentParameterException>(
            new HueSaturationParameters(0, 0, 0, false, double.NaN, 25, 0).Validate
        );
}
