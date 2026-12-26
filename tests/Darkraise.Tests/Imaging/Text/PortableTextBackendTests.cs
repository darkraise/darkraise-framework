using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Text.Portable;
using Darkraise.Imaging.Tiles;
using Darkraise.Tests.FontCollections;
using Darkraise.Tests.Fonts;
using Darkraise.Text.FontCollections;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Text;

/// <summary>
/// At 100 pixels an em every character is 50 wide and drawn as a box from 5 to 45 across and 0 to 70 above the baseline, and a
/// line is 109 high with its baseline at 80. Hebrew letters come from a second font, lower by half.
/// </summary>
public sealed class PortableTextBackendTests
{
    private const int Side = 256;

    private static readonly FontCollection Fonts = new FontCollectionBuilder()
        .Add(NamedFonts.Build("Boxes", outline: Box(70)))
        .Add(NamedFonts.Build("Hebrew", characters: [(0x5D0, 0x5EA)], outline: Box(35)))
        .Add(NamedFonts.Build("Lines", 700, outline: Box(10)))
        .Build();

    private static readonly PortableTextBackend Backend = new(Fonts);

    [Theory]
    [InlineData(TextAlignment.Left, 0)]
    [InlineData(TextAlignment.Center, -75)]
    [InlineData(TextAlignment.Right, -150)]
    [InlineData(TextAlignment.Justify, 0)]
    public void Point_text_is_aligned_at_its_anchor(TextAlignment alignment, double left)
    {
        using ITextLayout layout = Layout("a c\nabc ", style => style with { Alignment = alignment });

        AssertRect(new RectD(left, 0, 150, 218), layout.Metrics);
        Assert.Equal(new TextCaretMetrics((float)left, 109, 109), layout.HitTestTextPosition(4));
    }

    [Fact]
    public void A_paragraph_is_broken_and_aligned_in_its_box()
    {
        using ITextLayout layout = Layout("ab cd ef", style => style with { Alignment = TextAlignment.Right }, 270);

        AssertRect(new RectD(20, 0, 250, 218), layout.Metrics);
        Assert.Equal(170, layout.HitTestTextPosition(6).X);
    }

    [Fact]
    public void Justified_lines_share_the_rest_of_the_box_among_their_spaces()
    {
        using ITextLayout layout = Layout("a b c defg", style => style with { Alignment = TextAlignment.Justify }, 290);

        // Five characters of 50 and two spaces of 20 more; the last line stays as it is.
        Assert.Equal([0, 50, 120, 170, 240], Enumerable.Range(0, 5).Select(i => layout.HitTestTextPosition(i).X));
        Assert.Equal([0, 50], Enumerable.Range(6, 2).Select(i => layout.HitTestTextPosition(i).X));
        AssertRect(new RectD(0, 0, 290, 218), layout.Metrics);
    }

    [Fact]
    public void A_set_line_height_puts_the_baseline_at_four_fifths()
    {
        using ITextLayout layout = Layout("a\nb", style => style with { LineHeightFactor = 1.5 });

        AssertRect(new RectD(0, 0, 50, 300), layout.Metrics);
        AssertBoxes(Draw(layout), (5, 50, 40, 70), (5, 200, 40, 56));
    }

    [Theory]
    [InlineData("", 1, 0)]
    [InlineData("ab\n", 2, 0)]
    [InlineData("ab\r\n\r\n", 3, 0)]
    [InlineData("ab", 1, 100)]
    public void The_caret_at_the_end_stands_after_the_text(string text, int lines, float x)
    {
        using ITextLayout layout = Layout(text);

        Assert.Equal(109 * lines, layout.Metrics.Height, 1e-3);
        Assert.Equal(new TextCaretMetrics(x, 109 * (lines - 1), 109), layout.HitTestTextPosition(text.Length));
        Assert.Equal(text.Length, layout.HitTestPoint(1000, 1000));
    }

    [Fact]
    public void Hit_tests_invert_each_other()
    {
        const string Text = "ab cd\nef\u0301g";
        using ITextLayout layout = Layout(Text);

        ImmutableArray<int> boundaries = layout.ClusterBoundaries();

        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 9, 10], boundaries);
        foreach (int caret in boundaries)
        {
            TextCaretMetrics at = layout.HitTestTextPosition(caret);
            Assert.Equal(caret, layout.HitTestPoint(at.X + 1, at.Y + 1));
        }
    }

    // "ab" and three Hebrew letters: the letters run from right to left at 100 to 250.
    [Fact]
    public void Text_from_right_to_left_is_hit_from_its_right()
    {
        using ITextLayout layout = Layout("ab\u05D0\u05D1\u05D2");

        Assert.Equal([0, 50, 250, 200, 150, 100], Enumerable.Range(0, 6).Select(i => layout.HitTestTextPosition(i).X));
        Assert.Equal([2, 3, 3, 4, 5], new[] { 249f, 224f, 201f, 160f, 101f }.Select(x => layout.HitTestPoint(x, 10)));
        // The second Latin letter and the first Hebrew one lie apart.
        ImmutableArray<RectD> parts = layout.HitTestTextRange(1, 2);
        Assert.Equal(2, parts.Length);
        AssertRect(new RectD(50, 0, 50, 109), parts[0]);
        AssertRect(new RectD(200, 0, 50, 109), parts[1]);
    }

    [Fact]
    public void Glyphs_are_drawn_where_they_are_laid_out()
    {
        using ITextLayout layout = Layout("a\t\u05D0", anchor: new PointD(10, 20));

        // The tab is a space, which has a box here too, and the letter of the second font is half as high.
        AssertBoxes(Draw(layout), (15, 30, 40, 70), (65, 30, 40, 70), (115, 65, 40, 35));
    }

    [Fact]
    public void Runs_change_the_font_the_size_and_the_colour()
    {
        StyleRun[] runs =
        [
            new(1, 5, new RunStyleOverrides(null, null, null, 50, null, null, null)),
            new(1, 1, new RunStyleOverrides("Lines", new FontWeight(700), null, null, new ColorRgba(0, 0, 255, 255), null, null)),
        ];
        TextContent content = Content("abc") with { Runs = [.. runs] };
        using ITextLayout layout = Backend.CreateLayout(content, 72);

        byte[] pixels = Draw(layout);

        // 100, 50 and 50 pixels an em on one baseline.
        AssertBoxes(pixels, (5, 10, 40, 70), (52.5, 75, 20, 5), (77.5, 45, 20, 35));
        Assert.Equal((byte[])[255, 0, 0, 255], pixels.Skip(((77 * Side) + 60) * 4).Take(4));
        Assert.Equal((byte[])[0, 0, 255, 255], pixels.Skip(((77 * Side) + 85) * 4).Take(4));
    }

    [Fact]
    public void A_bold_and_slanted_face_is_made_where_the_family_has_none()
    {
        using ITextLayout plain = Layout("a", anchor: new PointD(20, 20)),
            made = Layout(
                "a",
                style => style with { Weight = new FontWeight(700), Style = FontStyle.Italic },
                anchor: new PointD(20, 20)
            );

        byte[] before = Draw(plain),
            after = Draw(made);

        // Two pixels heavier on each side; the top leans right by a fifth of its height.
        Assert.Equal((25, 65), Extent(before, 95));
        (int left, int right) = Extent(after, 95);
        Assert.InRange(left, 22, 25);
        Assert.InRange(right, 66, 70);
        Assert.InRange(Extent(after, 35).Left - left, 11, 13);
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(1, 50)]
    [InlineData(424, 400)]
    [InlineData(425, 450)]
    [InlineData(65535, 1000)]
    public void Weights_are_taken_in_steps(int asked, int taken)
    {
        Assert.Equal(taken, PortableFontCatalog.Request(new FontWeight((ushort)asked), FontStyle.Normal).Weight);
    }

    [Fact]
    public void The_scale_and_the_transform_enlarge_the_outlines()
    {
        TextContent content = Content("a") with { Transform = Matrix3x2D.Scale(3, 1) };
        using ITextLayout layout = Backend.CreateLayout(content, 72);
        byte[] pixels = new byte[Side * Side * 4];

        layout.RasterizeToBuffer(new RectI(0, 0, Side, Side), 0.5, pixels, TileFormat.Bgra8, Token);

        AssertBoxes(pixels, (7.5, 5, 60, 35));
    }

    [Theory]
    [InlineData(PixelDepth.Unorm8)]
    [InlineData(PixelDepth.Unorm16)]
    public void Tiles_and_buffers_hold_the_same_pixels(PixelDepth depth)
    {
        TileFormat format = depth == PixelDepth.Unorm8 ? TileFormat.Bgra8 : TileFormat.Bgra16;
        int bytes = depth == PixelDepth.Unorm8 ? 4 : 8;
        using ITextLayout layout = Layout("ab cd ef", anchor: new PointD(30.3, 200.7));
        TileStore store = TileStore.CreateForTests(1L << 26);
        TileSurface surface = TileSurface.CreateUniform(new SizeI(512, 512), format, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var region = new RectI(40, 210, 300, 90);
        byte[] buffer = new byte[region.Width * region.Height * bytes];

        layout.Rasterize(new ContentRasterRequest(region, 1, writer, Token));
        layout.RasterizeToBuffer(region, 1, buffer, format, Token);

        Assert.Contains(buffer, value => value != 0);
        for (int y = 0; y < 512; y++)
        {
            for (int x = 0; x < 512; x++)
            {
                ReadOnlySpan<byte> tile = writer.GetTileSpan(new TileIndex(x / 256, y / 256));
                ReadOnlySpan<byte> drawn = tile.Slice((((y % 256) * 256) + (x % 256)) * bytes, bytes);
                bool isInside = x >= region.X && x < region.Right && y >= region.Y && y < region.Bottom;
                ReadOnlySpan<byte> expected = isInside
                    ? buffer.AsSpan((((y - region.Y) * region.Width) + x - region.X) * bytes, bytes)
                    : new byte[bytes];
                if (!drawn.SequenceEqual(expected))
                    Assert.Fail($"The pixel at {x}, {y} differs.");
            }
        }
    }

    [Fact]
    public void Text_without_any_font_is_refused()
    {
        FontCollection none = new FontCollectionBuilder().Build(Token);

        Assert.Throws<TextBackendUnavailableException>(() => new PortableTextBackend(none).CreateLayout(Content("a"), 72));
        Assert.Throws<TextBackendUnavailableException>(() => new PortableTextBackend(none).CreateLayout(Content(""), 72));
        Assert.Throws<TextBackendUnavailableException>(() =>
            new PortableFontCatalog(none).Resolve("Arial", new FontWeight(400), FontStyle.Normal)
        );
    }

    [Fact]
    public async Task The_catalogue_tells_the_fonts_of_the_collection()
    {
        var catalog = new PortableFontCatalog(Fonts);

        ImmutableArray<FontFamilyInfo> families = await catalog.GetFamiliesAsync(Token);

        Assert.Equal(["Boxes", "Hebrew", "Lines"], families.Select(family => family.Name));
        Assert.Equal(new FontResolution("Lines", false), catalog.Resolve("lines", new FontWeight(400), FontStyle.Normal));
        Assert.Equal(new FontResolution("Boxes", true), catalog.Resolve("Missing", new FontWeight(400), FontStyle.Normal));
    }

    [Fact]
    public void The_option_keeps_what_the_host_set()
    {
        EngineOptions all = new EngineOptions().UsePortableText(Fonts),
            own = new EngineOptions { Text = FakeTextBackend.Instance }.UsePortableText(Fonts);

        Assert.IsType<PortableTextBackend>(all.Text);
        Assert.IsType<PortableFontCatalog>(all.Fonts);
        Assert.Same(FakeTextBackend.Instance, own.Text);
        Assert.IsType<PortableFontCatalog>(own.Fonts);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static byte[] Box(int height) =>
        GlyphBuilder.Simple([3], (50, 0, true), (50, height * 10, true), (450, height * 10, true), (450, 0, true));

    private static TextContent Content(string text) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = new TextStyle
            {
                FontFamily = "Boxes",
                Weight = new FontWeight(400),
                SizePt = 100,
                Color = new ColorRgba(255, 0, 0, 255),
            },
        };

    private static ITextLayout Layout(
        string text,
        Func<TextStyle, TextStyle>? change = null,
        double box = 0,
        PointD anchor = default
    )
    {
        TextContent content = Content(text);
        content = content with
        {
            Style = change?.Invoke(content.Style) ?? content.Style,
            Kind = box > 0 ? TextKind.Paragraph : TextKind.Point,
            BoxSize = new SizeD(box, 1000),
            Anchor = anchor,
        };
        return Backend.CreateLayout(content, 72);
    }

    private static byte[] Draw(ITextLayout layout)
    {
        byte[] pixels = new byte[Side * Side * 4];
        layout.RasterizeToBuffer(new RectI(0, 0, Side, Side), 1, pixels, TileFormat.Bgra8, Token);
        return pixels;
    }

    // The alpha is the share of each pixel the boxes cover, and nothing else is drawn.
    private static void AssertBoxes(byte[] pixels, params (double X, double Y, double Width, double Height)[] boxes)
    {
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                double covered = boxes.Sum(box => Share(x, box.X, box.X + box.Width) * Share(y, box.Y, box.Y + box.Height));
                int alpha = pixels[(((y * Side) + x) * 4) + 3];
                if (Math.Abs(alpha - (covered * 255)) > 1)
                    Assert.Fail($"The alpha at {x}, {y} is {alpha}, not {covered * 255}.");
            }
        }

        static double Share(int at, double from, double to) => Math.Max(0, Math.Min(at + 1, to) - Math.Max(at, from));
    }

    private static (int Left, int Right) Extent(byte[] pixels, int row)
    {
        int[] covered = [.. Enumerable.Range(0, Side).Where(x => pixels[(((row * Side) + x) * 4) + 3] > 127)];
        return (covered.Min(), covered.Max() + 1);
    }

    private static void AssertRect(RectD expected, RectD actual)
    {
        Assert.Equal(expected.X, actual.X, 1e-3);
        Assert.Equal(expected.Y, actual.Y, 1e-3);
        Assert.Equal(expected.Width, actual.Width, 1e-3);
        Assert.Equal(expected.Height, actual.Height, 1e-3);
    }
}
