using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Goldens;

// FR-DOC-04/FR-COLR-01: the 16 core blend modes at both depths, composited by the engine and
// compared against Photoshop reference renders (SCENES.md §Blend-mode scenes).
public sealed class BlendModeGoldenTests
{
    public static IEnumerable<object[]> Cases()
    {
        BlendMode[] core =
        [
            BlendMode.Normal,
            BlendMode.Multiply,
            BlendMode.Screen,
            BlendMode.Overlay,
            BlendMode.SoftLight,
            BlendMode.HardLight,
            BlendMode.ColorDodge,
            BlendMode.ColorBurn,
            BlendMode.LinearDodge,
            BlendMode.Darken,
            BlendMode.Lighten,
            BlendMode.Difference,
            BlendMode.Hue,
            BlendMode.Saturation,
            BlendMode.Color,
            BlendMode.Luminosity,
        ];
        foreach (var m in core)
        foreach (var d in new[] { ColorDepth.Bpc8, ColorDepth.Bpc16 })
            yield return [m, d];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void CoreBlendMode_MatchesPhotoshopReference(BlendMode mode, ColorDepth depth)
    {
        var assets = VerificationAssets.Locate();
        var backdrop = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/backdrop.png"));
        var source = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/source.png"));
        int bits = depth == ColorDepth.Bpc8 ? 8 : 16;
        var expected = Png.Decode(
            assets.Resolve("golden.blend-modes", $"ps-ref/{mode}-{bits}.png")
        );

        var store = TileStore.CreateForTests(1L << 30);
        var rev = GoldenSurfaces.TwoLayer(backdrop, source, mode, depth, store);
        var actual = GoldenSurfaces.CompositeToBuffer(rev);

        var tol = assets.Tolerances.For(
            "blend-modes",
            mode.ToString(),
            bits == 8 ? BitDepth.Eight : BitDepth.Sixteen
        );
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(
            diff.Pass,
            $"{mode} {bits}-bit: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}"
        );
    }
}
