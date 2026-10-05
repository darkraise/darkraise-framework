using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Goldens;

// FR-DOC-06 / doc 06 Open issue 1: the 3-point composite curve {(0,0),(0.25,0.5),(1,1)} over the
// backdrop, at both depths, against the Photoshop reference — this IS the OI-1 spline-vs-Photoshop
// interpolation validation (SCENES.md §Curves set).
public sealed class CurvesGoldenTests
{
    private const int Size = 256;

    public static IEnumerable<object[]> Depths()
    {
        yield return [ColorDepth.Bpc8, 8];
        yield return [ColorDepth.Bpc16, 16];
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public void ThreePointCurve_MatchesPhotoshopReference(ColorDepth depth, int bits)
    {
        var assets = VerificationAssets.Locate();
        var backdropBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/backdrop.png"));
        var expected = Png.Decode(
            assets.Resolve("golden.curves", $"ps-ref/composite-3pt-{bits}.png")
        );

        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(Size, Size);
        var backdrop = new RasterLayer(
            GoldenSurfaces.Layer(1, "backdrop", BlendMode.Normal, 1f),
            GoldenSurfaces.FromPixelBuffer(backdropBuf, depth, store),
            new PointI(0, 0)
        );
        var curve = new CurveDefinition(
            ImmutableArray.Create(new PointD(0, 0), new PointD(0.25, 0.5), new PointD(1, 1))
        );
        var curves = new AdjustmentLayer(
            GoldenSurfaces.Layer(2, "curves", BlendMode.Normal, 1f),
            AdjustmentKind.Curves,
            new CurvesParameters(curve, null, null, null)
        );

        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer
                .NewRoot(size)
                .WithChildren(ImmutableArray.Create<LayerNode>(backdrop, curves))
        );
        var actual = GoldenSurfaces.CompositeToBuffer(rev);

        var tol = assets.Tolerances.For(
            "curves",
            "composite-3pt",
            depth == ColorDepth.Bpc8 ? BitDepth.Eight : BitDepth.Sixteen
        );
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(
            diff.Pass,
            $"curves {bits}-bit: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}"
        );
    }
}
