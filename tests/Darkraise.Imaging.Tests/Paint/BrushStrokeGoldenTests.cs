using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// FR-TOOL-02 self-basis goldens: the antialiased brush rim vs the hard (no-AA) pencil edge (doc 05
// §Tip generation). Self basis — the deterministic integer dab engine pins its own render. Bootstrapped
// on first run under the Release gate; the composite is integer end-to-end so Debug and Release agree
// within the AA-rim tip tolerance.
public sealed class BrushStrokeGoldenTests
{
    private static readonly LayerId Background = new(1);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public Task Brush_AntialiasedEdge_MatchesSelfGolden() =>
        RunGolden(
            "brush-aa",
            new BrushParameters
            {
                DiameterPx = 44,
                Hardness = 0.5f,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.15f,
            },
            BrushToolKind.Brush
        );

    [Fact]
    public Task Pencil_HardEdge_MatchesSelfGolden() =>
        RunGolden(
            "pencil-hard",
            new BrushParameters
            {
                DiameterPx = 12,
                Hardness = 1f,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.1f,
            },
            BrushToolKind.Pencil
        );

    private static async Task RunGolden(string name, BrushParameters brush, BrushToolKind tool)
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using (
            var s = doc.BeginBrushStroke(
                new BrushStrokeDescriptor
                {
                    Tool = tool,
                    Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                    Foreground = Black,
                    Brush = brush,
                }
            )
        )
        {
            // A curved diagonal so both a straight run and a bend contribute edge pixels.
            foreach (var (x, y) in new[] { (24, 30), (48, 40), (72, 84), (100, 96) })
                s.Update(
                    InteractiveInput.Stroke(
                        new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0)
                    )
                );
            await s.CommitAsync(Ct);
        }

        var actual = LayerToBuffer(doc, Background);
        var assets = VerificationAssets.Locate();
        var dir = Path.Combine(assets.Root, "paint");
        var path = Path.Combine(dir, $"{name}-8.png");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(dir);
            Png.Encode(actual, path);
            return; // bootstrap-on-absent: the first run records the golden and passes
        }

        var expected = Png.Decode(path);
        var tol = assets.Tolerances.For("paint", name, BitDepth.Eight);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(
            diff.Pass,
            $"paint/{name}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}"
        );
    }

    private static PixelBuffer LayerToBuffer(Document doc, LayerId id)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        int w = layer.Surface.Size.Width,
            h = layer.Surface.Size.Height;
        var buf = PixelBuffer.Allocate(w, h, 4, BitDepth.Eight);
        var (tilesX, tilesY) = TileMath.TileCount(layer.Surface.Size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            using var lease = layer.Surface.ReadTile(new TileIndex(tx, ty));
            var px = lease.Pixels;
            for (int py = 0; py < 256; py++)
            for (int pxi = 0; pxi < 256; pxi++)
            {
                int x = tx * 256 + pxi,
                    y = ty * 256 + py;
                if (x >= w || y >= h)
                    continue;
                int o = (py * 256 + pxi) * 4;
                buf.SetSample(x, y, 0, px[o + 2]); // R
                buf.SetSample(x, y, 1, px[o + 1]); // G
                buf.SetSample(x, y, 2, px[o]); // B
                buf.SetSample(x, y, 3, px[o + 3]); // A
            }
        }
        return buf;
    }
}
