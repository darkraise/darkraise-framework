using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPreviewPlanTests
{
    private const int S = TileFormat.TileSize;

    private static CompiledDevelopPlan Plan(DevelopParameters p, SharpeningPreview preview) =>
        CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz, preview: preview);

    [Fact]
    public void APreview_SwitchesTheSpatialStageOn_EvenAtIdentity()
    {
        var plan = Plan(DevelopParameters.Defaults, SharpeningPreview.Masking);

        Assert.True(plan.HasSpatial);
        Assert.Equal(SharpeningPreview.Masking, plan.Spatial.Preview);
        Assert.False(Plan(DevelopParameters.Defaults, SharpeningPreview.None).HasSpatial);
    }

    [Fact]
    public void WithAPreview_TheAnalysisRuns_WhateverAmountHolds_AtTheFlooredSigma()
    {
        var s = Plan(DevelopParameters.Defaults, SharpeningPreview.Radius).Spatial;

        Assert.True(Sharpening.RunsAt(s, 3));
        Assert.Equal(Sharpening.MinSigma, Sharpening.SigmaAt(s, 3));
        Assert.Equal((int)MathF.Ceiling(3f * Sharpening.MinSigma) + 1, Sharpening.MarginAt(s, 3));
        Assert.False(Sharpening.RunsAt(Plan(DevelopParameters.Defaults, SharpeningPreview.None).Spatial, 0));
        var unfloored = Plan(DevelopParameters.Defaults, SharpeningPreview.None).Spatial;
        Assert.Equal(unfloored.SharpenRadius / 8, Sharpening.SigmaAt(unfloored, 3));
        Assert.True(Sharpening.SigmaAt(unfloored, 3) < Sharpening.MinSigma);
    }

    [Fact]
    public void ThePlanCache_TellsTwoStatesApart_ThatDifferOnlyInPreview()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var p = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 0.2 } };
        var dst = new byte[S * S * 4];
        var plain = h.RevisionWithDevelop(p);
        var masked = plain.WithDevelop(plain.Develop! with { Preview = SharpeningPreview.Masking });

        h.Provider.TryRenderLevelTile(plain, 0, new TileIndex(0, 0), dst);
        h.Provider.TryRenderLevelTile(plain, 0, new TileIndex(0, 0), dst);
        int afterPlain = h.Provider.CompileCount;
        h.Provider.TryRenderLevelTile(masked, 0, new TileIndex(0, 0), dst);

        Assert.Equal(afterPlain + 1, h.Provider.CompileCount);
    }
}
