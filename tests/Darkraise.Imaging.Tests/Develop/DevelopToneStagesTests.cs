using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopToneStagesTests
{
    private static byte[] Apply(DevelopParameters p, byte b, byte g, byte r)
    {
        var plan = CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var dst = new byte[4];
        plan.ProcessRow(new byte[] { b, g, r, 255 }, dst);
        return dst;
    }

    private static DevelopParameters Tone(ToneSettings t) =>
        DevelopParameters.Defaults with
        {
            Tone = t,
        };

    [Fact]
    public void PositiveShadows_LiftDarkPixelsMoreThanBrightOnes()
    {
        var p = Tone(new ToneSettings { Shadows = 60 });
        int darkLift = Apply(p, 40, 40, 40)[0] - 40;
        int brightLift = Apply(p, 210, 210, 210)[0] - 210;
        Assert.True(darkLift > 0, $"shadows did not lift the dark pixel (delta {darkLift})");
        Assert.True(
            darkLift > brightLift,
            $"shadows lifted {darkLift} dark vs {brightLift} bright"
        );
    }

    [Fact]
    public void NegativeHighlights_PullBrightPixelsMoreThanDarkOnes()
    {
        var p = Tone(new ToneSettings { Highlights = -60 });
        int darkDrop = 40 - Apply(p, 40, 40, 40)[0];
        int brightDrop = 210 - Apply(p, 210, 210, 210)[0];
        Assert.True(
            brightDrop > 0,
            $"highlights did not pull the bright pixel (delta {brightDrop})"
        );
        Assert.True(
            brightDrop > darkDrop,
            $"highlights pulled {brightDrop} bright vs {darkDrop} dark"
        );
    }

    [Fact]
    public void PositiveContrast_PushesAwayFromMidGrey()
    {
        var p = Tone(new ToneSettings { Contrast = 50 });
        Assert.True(Apply(p, 200, 200, 200)[0] > 200);
        Assert.True(Apply(p, 60, 60, 60)[0] < 60);
    }

    [Fact]
    public void MaximumContrast_DoesNotFlattenTheExtremes()
    {
        // Ruling 10. The original S-curve sent white to 1 + 0.25*contrast and clamped, collapsing
        // the top 20.7% of the range to solid white at +100. Distinct inputs must stay distinct.
        var p = Tone(new ToneSettings { Contrast = 100 });
        int a = Apply(p, 230, 230, 230)[0];
        int b = Apply(p, 245, 245, 245)[0];
        int c = Apply(p, 255, 255, 255)[0];
        Assert.True(a < b, $"230 and 245 collapsed together at {a}/{b}");
        Assert.True(b < c, $"245 and 255 collapsed together at {b}/{c}");

        int d = Apply(p, 0, 0, 0)[0];
        int e = Apply(p, 12, 12, 12)[0];
        int f = Apply(p, 28, 28, 28)[0];
        Assert.True(d < e, $"0 and 12 collapsed together at {d}/{e}");
        Assert.True(e < f, $"12 and 28 collapsed together at {e}/{f}");
    }

    [Fact]
    public void ContrastPreservesBlackAndWhite()
    {
        // The fixed points, asserted directly: contrast must never move pure black or pure white.
        var p = Tone(new ToneSettings { Contrast = 100 });
        Assert.Equal(0, Apply(p, 0, 0, 0)[0]);
        Assert.Equal(255, Apply(p, 255, 255, 255)[0]);
    }

    [Fact]
    public void MidGrey_IsTheContrastPivot()
    {
        var p = Tone(new ToneSettings { Contrast = 50 });
        Assert.InRange(Apply(p, 128, 128, 128)[0], 126, 130);
    }

    [Fact]
    public void ToneStages_PreserveNeutrality()
    {
        var p = Tone(
            new ToneSettings
            {
                Contrast = 40,
                Shadows = 30,
                Highlights = -25,
                Blacks = -15,
            }
        );
        var outp = Apply(p, 90, 90, 90);
        Assert.Equal(outp[0], outp[1]);
        Assert.Equal(outp[1], outp[2]);
    }

    [Fact]
    public void Saturation_MinusHundred_ProducesGrey()
    {
        var p = DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Saturation = -100 },
        };
        var outp = Apply(p, 40, 160, 220);
        Assert.InRange(System.Math.Abs(outp[0] - outp[1]), 0, 2);
        Assert.InRange(System.Math.Abs(outp[1] - outp[2]), 0, 2);
    }

    [Fact]
    public void Vibrance_MovesAMutedColourMoreThanASaturatedOne()
    {
        var p = DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Vibrance = 80 },
        };
        var muted = Apply(p, 110, 130, 150);
        var vivid = Apply(p, 0, 20, 250);
        int mutedSpread = System.Math.Abs(muted[2] - muted[0]) - System.Math.Abs(150 - 110);
        int vividSpread = System.Math.Abs(vivid[2] - vivid[0]) - System.Math.Abs(250 - 0);
        Assert.True(
            mutedSpread > vividSpread,
            $"muted moved {mutedSpread}, vivid moved {vividSpread}"
        );
    }

    [Fact]
    public void RepeatedRuns_AreBitIdentical()
    {
        // Determinism underpins every golden pinned above. Kernels are scalar in v0.18 (see the plan's
        // Global Constraints), so this guards against incidental state rather than a SIMD split.
        var p = Tone(
            new ToneSettings
            {
                Contrast = 35,
                Shadows = 20,
                Highlights = -15,
            }
        );
        var plan = CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var src = new byte[4096];
        System.Random.Shared.NextBytes(src);
        var a = new byte[src.Length];
        var b = new byte[src.Length];
        plan.ProcessRow(src, a);
        plan.ProcessRow(src, b);
        Assert.Equal(a, b);
    }

    [Fact]
    public void AllToneStagesZero_StaysPassthrough()
    {
        var plan = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        Assert.True(plan.IsPassthrough);
    }
}
