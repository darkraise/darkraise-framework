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

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    public void RasterizeToBuffer_MatchesTextParametricContent(double scale)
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
    }
}
