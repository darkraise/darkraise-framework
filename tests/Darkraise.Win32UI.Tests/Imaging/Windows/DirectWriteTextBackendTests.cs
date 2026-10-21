using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tests.Text;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Imaging;
using Xunit;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Windows;

[SystemFontDependent]
public sealed class DirectWriteTextBackendTests
{
    private static TextContent Point() =>
        new()
        {
            Kind = TextKind.Point,
            Text = "Hǵ Å",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                Style = FontStyle.Normal,
                SizePt = 48,
                Color = new ColorRgba(220, 40, 40, 255),
                Alignment = TextAlignment.Left,
            },
            Anchor = new PointD(8, 8),
        };

    // TestEngines.Text is DirectWrite in this project, so both sides render with DirectWrite: the test checks that
    // TextParametricContent passes region, scale and format to its backend unchanged, not that two renderers agree.
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    public void TextParametricContent_ForwardsToItsBackendUnchanged(double scale)
    {
        var region = new RectI(0, 0, 256, 128);
        var expected = new byte[region.Width * region.Height * 4];
        var actual = new byte[expected.Length];

        using (
            var content = new TextParametricContent(
                Point(),
                TextParametricContent.DefaultPpi,
                global::Darkraise.Imaging.Testing.TestEngines.Text
            )
        )
            ((IBufferParametricContent)content).RasterizeToBuffer(
                region,
                scale,
                expected,
                TileFormat.Bgra8,
                CancellationToken.None
            );
        using (var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi))
            layout.RasterizeToBuffer(region, scale, actual, TileFormat.Bgra8, CancellationToken.None);

        Assert.Contains(expected, b => b != 0);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Metrics_PlusAnchor_IsTheContentBounds()
    {
        using var content = new TextParametricContent(
            Point(),
            TextParametricContent.DefaultPpi,
            global::Darkraise.Imaging.Testing.TestEngines.Text
        );
        using var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi);
        var m = layout.Metrics;
        Assert.True(m.Width > 0 && m.Height > 0);
        Assert.Equal(content.ContentBoundsDoc, new RectD(8 + m.X, 8 + m.Y, m.Width, m.Height));
    }

    // Point text has no box, and its alignment places each line about the anchor: starting at it, centred on it,
    // or ending at it (doc 07, Point text).
    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    public void PointText_IsAlignedAboutItsAnchor(TextAlignment alignment)
    {
        var point = Point();
        var content = point with { Style = point.Style with { Alignment = alignment }, Anchor = new PointD(400, 8) };
        using var layout = new DirectWriteTextBackend().CreateLayout(content, TextParametricContent.DefaultPpi);
        var m = layout.Metrics;
        double expectedLeft = alignment switch
        {
            TextAlignment.Center => -m.Width / 2,
            TextAlignment.Right => -m.Width,
            _ => 0,
        };

        Assert.True(
            Math.Abs(m.X - expectedLeft) < 1,
            $"{alignment}: the line starts {m.X:F1} px from the anchor, expected about {expectedLeft:F1}"
        );

        var region = new RectI(0, 0, 800, 128);
        var pixels = new byte[region.Width * region.Height * 4];
        layout.RasterizeToBuffer(region, 1.0, pixels, TileFormat.Bgra8, CancellationToken.None);
        Assert.Contains(pixels, b => b != 0);
    }

    [Fact]
    public void HitTesting_RoundTripsACaret()
    {
        using var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi);
        var bounds = layout.ClusterBoundaries();
        Assert.Equal(0, bounds[0]);
        Assert.Equal(Point().Text.Length, bounds[^1]);

        var caret = layout.HitTestTextPosition(1);
        Assert.True(caret.Height > 0);
        Assert.Equal(1, layout.HitTestPoint(caret.X + 0.01f, caret.Y + (caret.Height / 2)));
        Assert.NotEmpty(layout.HitTestTextRange(0, 2));
    }

    [Fact]
    public void AfterDispose_EveryMember_IsRefused()
    {
        var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi);
        layout.Dispose();
        var region = new RectI(0, 0, 8, 8);

        Assert.Throws<ObjectDisposedException>(() => layout.Metrics);
        Assert.Throws<ObjectDisposedException>(() => layout.ClusterBoundaries());
        Assert.Throws<ObjectDisposedException>(() => layout.HitTestPoint(1, 1));
        Assert.Throws<ObjectDisposedException>(() => layout.HitTestTextPosition(0));
        Assert.Throws<ObjectDisposedException>(() => layout.HitTestTextRange(0, 1));
        Assert.Throws<ObjectDisposedException>(() =>
            layout.RasterizeToBuffer(region, 1.0, new byte[8 * 8 * 4], TileFormat.Bgra8, CancellationToken.None)
        );
        // The guard runs before the target is touched, so no surface writer is needed.
        var request = new ContentRasterRequest(region, 1.0, null!, CancellationToken.None);
        Assert.Throws<ObjectDisposedException>(() => layout.Rasterize(request));
    }

    [Fact]
    public void ATranslation_MovesTheInk()
    {
        var region = new RectI(0, 0, 256, 128);
        var plain = new byte[region.Width * region.Height * 4];
        var moved = new byte[plain.Length];
        using (var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi))
            layout.RasterizeToBuffer(region, 1.0, plain, TileFormat.Bgra8, CancellationToken.None);
        using (
            var layout = new DirectWriteTextBackend().CreateLayout(
                Point() with
                {
                    Transform = Matrix3x2D.Translation(100, 0),
                },
                TextParametricContent.DefaultPpi
            )
        )
            layout.RasterizeToBuffer(region, 1.0, moved, TileFormat.Bgra8, CancellationToken.None);

        Assert.True(InkInColumns(plain, region.Width, 0, 100) > 0);
        Assert.Equal(0, InkInColumns(moved, region.Width, 0, 100));
        Assert.True(InkInColumns(moved, region.Width, 100, region.Width) > 0);
    }

    [Fact]
    public void ClusterBoundaries_OfEmptyText_IsTheSingleBoundaryZero()
    {
        using var layout = new DirectWriteTextBackend().CreateLayout(
            Point() with
            {
                Text = "",
            },
            TextParametricContent.DefaultPpi
        );

        Assert.Equal(ImmutableArray.Create(0), layout.ClusterBoundaries());
    }

    private static int InkInColumns(byte[] pixels, int width, int from, int to)
    {
        int ink = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            int x = (i / 4) % width;
            if (x >= from && x < to && pixels[i] != 0)
                ink++;
        }
        return ink;
    }
}
