using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using static Darkraise.Win32UI.Tests.WebViewPainting;

namespace Darkraise.Win32UI.Tests;

// Text in a font that the page brought along: glyphs are bars 50 wide and 70 high at 100 px, 5 px into an advance of 60.
public sealed class WebViewPageFontTests
{
    private static Page Opened(string style, string text, TestFont? font = null)
    {
        string source = (font ?? TestFont.Of("ab ", 600)).DataUri();
        var page = new Page(
            $"<style>@font-face{{font-family:X;src:url({source})}} p{{margin:0;font:100px/1 X;{style}}}</style><p>{text}</p>"
        );
        page.Settle();
        Assert.All(page.List.Items.OfType<TextRunItem>().Where(run => run.Text[0] != 'z'), run => Assert.NotNull(run.PageFont));
        return page;
    }

    private static RecordingDrawingContext.RecordedRect[] Fills(RecordingDrawingContext context) =>
        [.. context.Rects.Where(rect => rect.Op == "FillPath")];

    private static void Box(float x, float y, float width, float height, RecordingDrawingContext.RecordedRect actual) =>
        NearRect(new DisplayRect(x, y, width, height), actual);

    [Fact]
    public void Letters_are_filled_where_the_layout_put_them_and_never_by_the_system()
    {
        using Page page = Opened("letter-spacing:.25px;color:rgb(255,0,0)", "a b");

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect fill = Assert.Single(Fills(context));
        Box(5, 10, 170.5f, 70, fill);
        Assert.Equal(Red, fill.Color);
        // The font's space is a bar too.
        Assert.Equal(
            [5f, 55f, 65.25f, 115.25f, 125.5f, 175.5f],
            context.PathPoints[^1].Select(point => point.X).Distinct().Order()
        );
        Assert.Empty(context.Shapes);
        Assert.Empty(context.ShapedDraws);
    }

    // The letter is a bar from (5, 10) to (55, 80).
    [Theory]
    [InlineData(4, 50, 255, 255)]
    [InlineData(6, 50, 255, 0)]
    [InlineData(54, 78, 255, 0)]
    [InlineData(56, 50, 255, 255)]
    [InlineData(30, 8, 255, 255)]
    [InlineData(30, 82, 255, 255)]
    public void Direct2D_fills_the_letters_outline(int x, int y, int red, int green)
    {
        using Page page = Opened("color:rgb(255,0,0)", "a");

        D2DOffscreenHarness.Surface surface = D2DOffscreenHarness.Render(
            200,
            context =>
            {
                context.FillRectangle(0, 0, 200, 200, Color.White);
                page.Painter.Paint(context, page.List, page.Web.Images, new WebPaintOptions());
            }
        );

        Assert.Equal(((byte)red, (byte)green), (surface.At(x, y).R, surface.At(x, y).G));
    }

    [Fact]
    public void A_character_the_font_lacks_is_drawn_by_the_system()
    {
        using Page page = Opened("", "az");

        RecordingDrawingContext context = page.Paint();

        Box(5, 10, 50, 70, Assert.Single(Fills(context)));
        Assert.Equal("z", Assert.Single(context.ShapedDraws).Text);
    }

    // The baseline is on a whole device pixel, and the letters along it where they fall.
    [Theory]
    [InlineData(1, 0.4f, 10)]
    [InlineData(1, 0.6f, 11)]
    [InlineData(1.5f, 0.6f, 16)]
    public void The_baseline_is_on_a_device_pixel(float zoom, float offset, float top)
    {
        using Page page = Opened(FormattableString.Invariant($"position:absolute;left:.3px;top:{offset}px"), "a");

        RecordingDrawingContext.RecordedRect fill = Assert.Single(Fills(page.Paint(new WebPaintOptions { Zoom = zoom })));

        Box(5.3f * zoom, top, 50 * zoom, 70 * zoom, fill);
    }

    [Theory]
    [InlineData("rgb(0,0,0)", new byte[] { 255 }, 0)]
    [InlineData("rgba(0,0,0,.4)", new byte[] { 102 }, 0)]
    [InlineData("rgb(255,255,255)", new byte[] { 255, 240 }, 0)]
    [InlineData("rgba(255,255,255,.4)", new byte[] { 255, 240 }, 0.4f)]
    public void Light_letters_get_fuller_edges_and_are_translucent_as_a_whole(string color, byte[] alphas, float opacity)
    {
        using Page page = Opened($"color:{color}", "a");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(alphas, Fills(context).Select(fill => fill.Color.A));
        Assert.Equal(opacity > 0 ? [opacity] : [], context.OpacityPushes);
        Assert.Equal(0, context.ClipDepth);
    }

    [Fact]
    public void A_sharp_shadow_is_the_letters_once_more_and_a_blurred_one_pixels_under_them()
    {
        using Page page = Opened("color:rgb(0,0,255);text-shadow:1px 2px rgb(255,0,0),10px 20px 10px rgb(0,0,0)", "a");

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedImage blurred = Assert.Single(context.Images);
        RecordingDrawingContext.RecordedRect[] fills = Fills(context);
        Assert.Equal([Red, Blue], fills.Select(fill => fill.Color));
        Box(6, 12, 50, 70, fills[0]);
        Assert.True(blurred.Sequence < fills[0].Sequence);
        // Three deviations of 5 px around the letter, moved by the offset.
        Assert.InRange(blurred.DestX, -1, 0);
        Assert.InRange(blurred.DestX + blurred.DestW, 80, 82);
        Assert.InRange(blurred.DestY, 14, 15);
        Assert.InRange(blurred.DestY + blurred.DestH, 115, 117);
    }

    [Fact]
    public void A_line_under_letters_leaves_out_the_ink_of_each_font()
    {
        using Page page = Opened("text-decoration:underline rgb(255,0,0) 2px;text-underline-offset:-30px", "ab");

        RecordingDrawingContext.RecordedRect[] parts =
        [
            .. page.Paint().Rects.Where(rect => rect.Color == Red).OrderBy(rect => rect.X),
        ];

        Assert.True(parts.Length > 1);
        Assert.DoesNotContain(parts, part => part.X < 55 && part.Right() > 5);
        Assert.DoesNotContain(parts, part => part.X < 115 && part.Right() > 65);
    }

    [Fact]
    public void A_background_shows_through_the_letters()
    {
        using Page page = Opened("background:rgb(255,0,0);background-clip:text;color:transparent", "ab");

        RecordingDrawingContext context = page.Paint();

        Box(5, 10, 110, 70, Assert.Single(context.PathClips));
        Assert.DoesNotContain(Fills(context), fill => fill.Color != Red);
    }

    // An outline that is kept counts each time it is shown.
    [Fact]
    public void Letters_that_clip_a_background_count_against_what_a_frame_shows()
    {
        using Page page = Opened("background:rgb(255,0,0);background-clip:text;color:transparent", "ab<br>ab");
        Box(5, 10, 110, 170, Assert.Single(page.Paint().PathClips));

        page.Painter.MostPagePoints = 8;

        Box(5, 10, 110, 70, Assert.Single(page.Paint().PathClips));
    }

    [Fact]
    public void A_glyph_in_colours_is_drawn_from_its_pixels_and_as_translucent_as_the_text()
    {
        TestFont font = new TestFont { Colored = 'c' }
            .With("a", 600)
            .With("b", 300)
            .With("c", 600);
        using Page page = Opened("color:rgba(0,0,255,.5)", "ac", font);

        RecordingDrawingContext context = page.Paint();

        Box(5, 10, 50, 70, Assert.Single(Fills(context)));
        RecordingDrawingContext.RecordedImage image = Assert.Single(context.Images);
        Near(0.5f, image.Opacity);
        int x = (int)(60 + 15 - image.DestX),
            y = (int)(45 - image.DestY);
        Assert.Equal([255, 0, 0, 255], image.Pixels!.Skip(4 * (y * image.PixelWidth + x)).Take(4));
    }

    [Fact]
    public void Shapes_and_pixels_are_kept_while_they_are_drawn_and_then_let_go()
    {
        using Page page = Opened("text-shadow:0 0 9px red", "ab");

        page.Paint();
        (int runs, long points, long bytes) = page.Painter.PageText;
        RecordingDrawingContext again = page.Paint();

        Assert.Equal(1, runs);
        Assert.Equal(8, points);
        Assert.True(bytes > 0);
        Assert.Equal(0, again.PathsCreated);
        var empty = new DisplayList([], [], 400, 300);
        for (int frame = 0; frame < 3; frame++)
            page.Painter.Paint(new RecordingDrawingContext(), empty, null, new WebPaintOptions());
        Assert.Equal((0, 0L, 0L), page.Painter.PageText);
    }

    [Fact]
    public void Only_what_shows_of_a_long_line_is_made()
    {
        using Page page = Opened("white-space:nowrap", new string('a', 100_000));

        page.Paint();

        // 68 letters are as wide as a piece, and a piece beside the page may reach into it.
        Assert.InRange(page.Painter.PageText.Points, 4, 4 * 2 * 69);
    }

    // The font of a page decides what its glyphs cost: what a frame has no time or room for it leaves out, and never gives to the
    // system.
    [Fact]
    public void Letters_past_what_a_frame_may_take_wait_for_the_next()
    {
        using Page page = Opened("text-shadow:0 0 9px red", "ab<br>ba");
        page.Painter.MostTextTime = TimeSpan.Zero;

        RecordingDrawingContext none = page.Paint();

        Assert.Empty(Fills(none));
        Assert.Empty(none.ShapedDraws);
        Assert.True(page.Painter.LacksTime);

        page.Painter.MostTextTime = TimeSpan.FromMinutes(1);
        page.Painter.MostPagePoints = 8;
        Assert.Single(Fills(page.Paint()));
        Assert.False(page.Painter.LacksTime);

        page.Painter.MostPagePoints = 1000;
        page.Painter.MostPagePixels = 1;
        RecordingDrawingContext whole = page.Paint();
        Assert.Equal(2, Fills(whole).Length);
        Assert.Empty(whole.Images);
    }

    // What a selection, a find or a highlight recolours keeps its font.
    [Fact]
    public void Selected_letters_are_filled_in_the_selections_colour()
    {
        using Page page = Opened("color:rgb(0,0,0)", "ab<style>::selection{color:rgb(255,0,0)}</style>");
        Assert.True(page.Web.DispatchKey(new WebKeyEvent("a", WebModifiers.Control)));
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(Red, Assert.Single(Fills(context)).Color);
        Assert.Empty(context.ShapedDraws);
    }
}
