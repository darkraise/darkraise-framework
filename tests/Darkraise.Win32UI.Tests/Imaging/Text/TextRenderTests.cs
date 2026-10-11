using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Text;

// FR-TXT-01 / NFR-13(a): deterministic text goldens through the DirectWrite glyph-run analysis
// rasterizer. Self-referential regression basis (D25) — Photoshop parity is not claimed for glyph
// anti-aliasing (doc 07 §Testing). Goldens render with the system "Segoe UI" face pending an
// owner-supplied bundled OFL font; a missing golden bootstraps (writes then compares) like Stage 0.
//
// [SystemFontDependent] because of that: these goldens are pixels of a Windows-shipped face, so they only
// hold on a machine whose Segoe UI matches the pin. The hosted CI runner's does not — see the attribute for
// the measured deltas and the standing adjudication that says not to re-pin or loosen tolerance.
[SystemFontDependent]
public sealed class TextRenderTests
{
    private const string Family = "Segoe UI";

    private static TextContent PointText() =>
        new()
        {
            Kind = TextKind.Point,
            Text = "Hǵ Å", // "Hǵ Å" — diacritics exercise ink above the cap line
            Style = new TextStyle
            {
                FontFamily = Family,
                Weight = new FontWeight(400),
                Style = FontStyle.Normal,
                SizePt = 48,
                Color = new ColorRgba(220, 40, 40, 255),
                Alignment = TextAlignment.Left,
            },
            Anchor = new PointD(8, 8),
        };

    private static TextContent ParagraphText() =>
        new()
        {
            Kind = TextKind.Paragraph,
            Text = "The quick brown fox jumps over the lazy dog near the calm riverbank.",
            Style = new TextStyle
            {
                FontFamily = Family,
                Weight = new FontWeight(400),
                Style = FontStyle.Normal,
                SizePt = 18,
                Color = new ColorRgba(30, 120, 60, 255),
                Alignment = TextAlignment.Justify,
                LineHeightFactor = 1.3,
            },
            Anchor = new PointD(8, 8),
            BoxSize = new SizeD(240, 240),
        };

    [Fact]
    public void RenderPointText_IsDeterministic_AndMatchesBundledFontGolden()
    {
        var assets = VerificationAssets.Locate();
        using var content = new TextParametricContent(PointText(), TextParametricContent.DefaultPpi, TestEngines.Text);
        var a = Render(content, new SizeI(256, 128), ColorDepth.Bpc8);
        var b = Render(content, new SizeI(256, 128), ColorDepth.Bpc8);
        Assert.Equal(Hash(a), Hash(b));

        var golden = BootstrapOrLoad(assets, "point-48.png", a);
        var tol = assets.Tolerances.For("text", "point-render", BitDepth.Eight);
        var diff = ImageCompare.Diff(a, golden, tol);
        Assert.True(diff.Pass, $"point 8-bit: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}");
    }

    [Fact]
    public void RenderPointText_16Bit_IsDeterministic_AndMatchesGolden()
    {
        var assets = VerificationAssets.Locate();
        using var content = new TextParametricContent(PointText(), TextParametricContent.DefaultPpi, TestEngines.Text);
        var a = Render(content, new SizeI(256, 128), ColorDepth.Bpc16);
        var b = Render(content, new SizeI(256, 128), ColorDepth.Bpc16);
        Assert.Equal(Hash(a), Hash(b));

        var golden = BootstrapOrLoad(assets, "point-48-16.png", a);
        var tol = assets.Tolerances.For("text", "point-render", BitDepth.Sixteen);
        var diff = ImageCompare.Diff(a, golden, tol);
        Assert.True(diff.Pass, $"point 16-bit: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}");
    }

    [Fact]
    public void RenderParagraphJustified_IsDeterministic_AndMatchesGolden()
    {
        var assets = VerificationAssets.Locate();
        using var content = new TextParametricContent(ParagraphText(), TextParametricContent.DefaultPpi, TestEngines.Text);
        var a = Render(content, new SizeI(256, 256), ColorDepth.Bpc8);
        var b = Render(content, new SizeI(256, 256), ColorDepth.Bpc8);
        Assert.Equal(Hash(a), Hash(b));

        var golden = BootstrapOrLoad(assets, "para-justify.png", a);
        var tol = assets.Tolerances.For("text", "paragraph-render", BitDepth.Eight);
        var diff = ImageCompare.Diff(a, golden, tol);
        Assert.True(diff.Pass, $"paragraph: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}");
    }

    [Fact]
    public void ContentBounds_IsNonEmpty_ForPointText()
    {
        using var content = new TextParametricContent(PointText(), TextParametricContent.DefaultPpi, TestEngines.Text);
        var bounds = content.ContentBoundsDoc;
        Assert.True(bounds.Width > 0 && bounds.Height > 0, $"bounds={bounds}");
    }

    private static PixelBuffer BootstrapOrLoad(VerificationAssets assets, string name, in PixelBuffer actual)
    {
        string path = Path.Combine(assets.Root, "golden", "text", name);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Png.Encode(actual, path);
        }
        return Png.Decode(path);
    }

    // Renders a parametric content unit into a fresh transparent tile surface at the given depth,
    // then reads the straight-RGBA result back into a PixelBuffer for golden comparison.
    private static PixelBuffer Render(IParametricContent content, SizeI size, ColorDepth depth)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var format = depth == ColorDepth.Bpc8 ? TileFormat.Bgra8 : TileFormat.Bgra16;
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        TileSurface result;
        using (var writer = new SurfaceWriter(surface, store))
        {
            var region = new EngineRectI(0, 0, size.Width, size.Height);
            content.Rasterize(new ContentRasterRequest(region, 1.0, writer, CancellationToken.None));
            result = writer.Complete(out var delta);
            delta.Dispose();
        }
        return ReadSurface(result, size, depth);
    }

    private static PixelBuffer ReadSurface(TileSurface surface, SizeI size, ColorDepth depth)
    {
        bool wide = depth == ColorDepth.Bpc16;
        var buffer = PixelBuffer.Allocate(size.Width, size.Height, 4, wide ? BitDepth.Sixteen : BitDepth.Eight);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            var span = lease.Pixels;
            var span16 = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int baseX = tx * TileFormat.TileSize,
                baseY = ty * TileFormat.TileSize;
            for (int py = 0; py < TileFormat.TileSize; py++)
            for (int px = 0; px < TileFormat.TileSize; px++)
            {
                int x = baseX + px,
                    y = baseY + py;
                if (x >= size.Width || y >= size.Height)
                    continue;
                int i = py * TileFormat.TileSize + px;
                if (wide)
                {
                    buffer.SetSample(x, y, 0, span16[i * 4 + 2]); // R
                    buffer.SetSample(x, y, 1, span16[i * 4 + 1]); // G
                    buffer.SetSample(x, y, 2, span16[i * 4]); // B
                    buffer.SetSample(x, y, 3, span16[i * 4 + 3]); // A
                }
                else
                {
                    buffer.SetSample(x, y, 0, span[i * 4 + 2]);
                    buffer.SetSample(x, y, 1, span[i * 4 + 1]);
                    buffer.SetSample(x, y, 2, span[i * 4]);
                    buffer.SetSample(x, y, 3, span[i * 4 + 3]);
                }
            }
        }
        return buffer;
    }

    private static string Hash(in PixelBuffer buffer) => Convert.ToHexString(SHA256.HashData(buffer.Data));
}
