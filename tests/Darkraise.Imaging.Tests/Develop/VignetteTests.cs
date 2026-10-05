using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class VignetteTests
{
    private const int S = TileFormat.TileSize;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly RectD Frame = new(0, 0, 400, 300);

    private static VignetteStage Stage(
        double amount = -50,
        double midpoint = 50,
        double roundness = 0,
        double feather = 50,
        double highlights = 0
    ) =>
        new(
            new VignetteSettings
            {
                Amount = amount,
                Midpoint = midpoint,
                Roundness = roundness,
                Feather = feather,
                Highlights = highlights,
            }
        );

    private static DevelopParameters Vignetted(double amount, double highlights = 0) =>
        DevelopParameters.Defaults with
        {
            Effects = new EffectsSettings
            {
                Vignette = new VignetteSettings { Amount = amount, Highlights = highlights },
            },
        };

    [Fact]
    public void TheMask_IsZeroAtTheCentre_AndOneInTheCorners()
    {
        var v = Stage();
        Assert.Equal(0f, v.Mask(200, 150, Frame));
        Assert.Equal(1f, v.Mask(0, 0, Frame));
        Assert.Equal(1f, v.Mask(400, 300, Frame));
    }

    [Fact]
    public void TheMask_IsSymmetricAboutTheFrameCentre()
    {
        var v = Stage(roundness: -40);
        Assert.Equal(v.Mask(50, 70, Frame), v.Mask(350, 230, Frame), 6);
        Assert.Equal(v.Mask(50, 70, Frame), v.Mask(350, 70, Frame), 6);
    }

    [Fact]
    public void MidpointZero_FeatherFull_LeavesTheCentreUntouched()
    {
        Assert.Equal(0f, Stage(midpoint: 0, feather: 100).Mask(200, 150, Frame));
    }

    [Fact]
    public void RoundnessFull_IsACircle()
    {
        var v = Stage(roundness: 100);
        double r = Math.Sqrt(200 * 150);
        Assert.Equal(v.Mask(200 + 0.7 * r, 150, Frame), v.Mask(200, 150 + 0.7 * r, Frame), 5);
    }

    [Fact]
    public void RoundnessNegative_IsARoundedRectangle()
    {
        // At the frame's corner direction a rounded rectangle reaches further than an ellipse.
        var rect = Stage(roundness: -100);
        var ellipse = Stage(roundness: 0);
        Assert.True(
            rect.Mask(200 + 0.7 * 200, 150 + 0.7 * 150, Frame)
                < ellipse.Mask(200 + 0.7 * 200, 150 + 0.7 * 150, Frame)
        );
    }

    private static byte[] RenderFlat(DevelopParameters p, byte grey)
    {
        var plan = CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var row = new byte[S * 4];
        for (int i = 0; i < S; i++)
            (row[i * 4], row[i * 4 + 1], row[i * 4 + 2], row[i * 4 + 3]) = (grey, grey, grey, 255);
        var placement = new VignettePlacement(0, Matrix3x2D.Identity, new RectD(0, 0, S, S));
        var output = new byte[S * S * 4];
        for (int y = 0; y < S; y++)
            plan.ProcessRow(row, output.AsSpan(y * S * 4, S * 4), placement, 0, y);
        return output;
    }

    [Fact]
    public void HighlightsFull_ProtectsWhite()
    {
        var output = RenderFlat(Vignetted(-100, 100), 255);
        Assert.Equal(255, output[2]);
    }

    [Fact]
    public void Darkening_DarkensTheCorner_AndNotTheCentre()
    {
        var output = RenderFlat(Vignetted(-80), 160);
        int centre = ((S / 2) * S + S / 2) * 4;
        Assert.InRange(output[centre + 2], 159, 161);
        Assert.True(output[2] < 120);
    }

    [Fact]
    public void Lightening_NeverClips()
    {
        var output = RenderFlat(Vignetted(100), 250);
        // Pixel (25, 128) sits near delta 0.8 on the long axis, where the mask is about 0.5: the
        // spec's c + (1 - c)·k·M stays below white there, while an additive lift would clip to 255.
        int partial = (128 * S + 25) * 4 + 2;
        Assert.InRange(output[partial], (byte)251, (byte)254);
        Assert.True(output[2] > 250);
    }

    [Theory]
    [InlineData(0, 921, 382, 921.5, 382.5)]
    [InlineData(1, 460, 191, 921, 383)]
    [InlineData(2, 230, 95, 922, 382)]
    public void APixelAtAnyLevel_IsMaskedAtItsCentre(
        int level,
        int x,
        int y,
        double fullX,
        double fullY
    )
    {
        // Points near delta 0.8 on the frame's long axis, inside the smoothstep band (0.5375 to
        // 1.0625 at Midpoint 50, Feather 50), where a half-pixel error in the centre convention shows.
        var plan = CompiledDevelopPlan.Compile(
            Vignetted(-60),
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        var frame = new RectD(0, 0, 1024, 768);
        var placement = new VignettePlacement(level, Matrix3x2D.Identity, frame);
        float expected = new VignetteStage(new VignetteSettings { Amount = -60 }).Mask(
            fullX,
            fullY,
            frame
        );
        Assert.InRange(expected, 0.05f, 0.95f);
        Assert.Equal(expected, plan.VignetteMask(placement, x, y), 6);
    }

    [Fact]
    public async Task ACroppedStraightenedVignette_BakesWhatThePreviewShowed()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var crop = new DevelopCrop(4, new RectD(64 + 90, 128 + 70, 300, 200));
        await session.UpdateAsync(new DevelopSessionValue(Vignetted(-70), crop, false), Ct);
        var preview = DevelopFollowsGeometryTests.CanvasTiles(h.Document);

        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(
            preview,
            DevelopFollowsGeometryTests.CanvasTiles(h.Document)
        );
    }

    [Fact]
    public async Task AnUncroppedVignette_BakesWhatThePreviewShowed_OnTheV035Path()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var p = Vignetted(-70) with
        {
            Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 40 } },
        };
        await session.UpdateAsync(p with { Effects = new EffectsSettings() }, Ct);
        var unvignetted = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        await session.UpdateAsync(p, Ct);
        var preview = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        // Preview-equals-bake also holds with the vignette dropped from both; the corner tile must
        // actually darken on this spatial path.
        Assert.False(
            unvignetted[0].AsSpan().SequenceEqual(preview[0]),
            "the vignette did not reach the spatial render path"
        );
        await session.CommitAsync(Ct);
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(
            preview,
            DevelopFollowsGeometryTests.CanvasTiles(h.Document)
        );
    }

    [Fact]
    public async Task AnUncroppedVignette_WithNoSpatialStage_ReachesThePreviewAndTheBake()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var p = Vignetted(-70);
        await session.UpdateAsync(p with { Effects = new EffectsSettings() }, Ct);
        var unvignetted = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        await session.UpdateAsync(p, Ct);
        var preview = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        Assert.False(
            unvignetted[0].AsSpan().SequenceEqual(preview[0]),
            "the vignette did not reach the preview's row loop"
        );
        await session.CommitAsync(Ct);
        var baked = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        Assert.False(
            unvignetted[0].AsSpan().SequenceEqual(baked[0]),
            "the vignette did not reach the bake's row loop"
        );
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(preview, baked);
    }

    [Fact]
    public async Task TheVignette_FollowsTheCropFrame()
    {
        using var h = DevelopTestHarness.WithPaintedSource(
            512,
            384,
            (_, _) => ((byte)128, (byte)128, (byte)128)
        );
        // A flat source, so any asymmetry about the crop's centre is the vignette's.
        using var pyramid = h.CreateSourcePyramid();
        var g = new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(-100, -60));
        var frame = new RectD(0, 0, 300, 200);
        var plan = CompiledDevelopPlan.Compile(
            Vignetted(-80),
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        var dst = new byte[300 * 200 * 4];
        DevelopRegionRenderer.Render(
            plan,
            pyramid,
            null,
            g,
            frame,
            0,
            new RectI(0, 0, 300, 200),
            dst,
            300 * 4,
            PlanePool.Shared,
            Ct
        );
        byte At(int x, int y) => dst[(y * 300 + x) * 4 + 2];
        Assert.Equal(At(20, 100), At(279, 100));
        Assert.True(At(150, 100) > At(20, 100));
    }
}
