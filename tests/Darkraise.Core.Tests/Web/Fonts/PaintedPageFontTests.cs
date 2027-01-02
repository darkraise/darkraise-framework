using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Text.Fonts;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Fonts;

/// <summary>What a painter gets of text in the fonts of a page.</summary>
[Trait("Category", "Webview")]
public sealed class PaintedPageFontTests
{
    private static List<DisplayItem> Painted(string style, string text, TestFont? font = null)
    {
        string source = (font ?? TestFont.Of("ab ", 600)).DataUri();
        using Scripted.Page page = Scripted.OpenHtml(
            $"<!doctype html><style>@font-face{{font-family:X;src:url({source})}} body{{margin:0}} p{{margin:0;font:100px/1 X;{style}}}</style><p>{text}</p>"
        );
        page.Settle();
        return [.. page.View.Frame!.Items.Where(item => item is TextRunItem or DecorationItem)];
    }

    [Fact]
    public void A_line_in_several_fonts_is_painted_in_parts()
    {
        TextRunItem[] runs = [.. Painted("", "abzzab").Cast<TextRunItem>()];
        Assert.Equal(["ab", "zz", "ab"], runs.Select(run => run.Text));
        Assert.Equal([true, false, true], runs.Select(run => run.PageFont is not null));
        Assert.Equal(0, runs[0].X);
        Assert.Equal(120, runs[1].X);
        Assert.Equal(runs[1].X + runs[1].Width, runs[2].X);
        Assert.All(runs, run => Assert.True(run.Font.Value >= 0));
        Assert.Same(runs[0].PageFont, runs[2].PageFont);
    }

    [Fact]
    public void The_glyphs_of_a_run_stand_where_the_layout_put_them()
    {
        TextRunItem run = Assert.Single(Painted("letter-spacing:10px", "a b").Cast<TextRunItem>());
        PageTextFont font = run.PageFont!;
        Assert.Equal(100, font.Size);
        Assert.Equal(
            [new PageGlyph(2, 0, 0), new PageGlyph(1, 70, 0), new PageGlyph(3, 140, 0)],
            font.Place(run.Text, run.Advances)
        );
        var outline = new Bounds();
        font.WriteGlyph(2, outline);
        Assert.Equal("0.05 -0.7 0.55 0", outline.ToString());
        var whole = new Bounds();
        font.WriteOutline(run.Text, run.Advances, whole);
        Assert.Equal("5 -70 195 0", whole.ToString());
    }

    [Fact]
    public void Glyphs_of_a_run_from_right_to_left_lie_in_the_order_of_the_eye()
    {
        TestFont font = new TestFont().With("\u05D0", 600).With("\u05D1", 400);
        TextRunItem run = Assert.Single(Painted("direction:rtl;letter-spacing:10px", "\u05D0\u05D1", font).Cast<TextRunItem>());

        Assert.Equal([70, 50], run.Advances);
        Assert.Equal([new PageGlyph(2, 0, 0), new PageGlyph(1, 50, 0)], run.PageFont!.Place(run.Text, run.Context, run.Advances));
        var whole = new Bounds();
        run.PageFont.WriteOutline(run.Text, run.Context, run.Advances, whole);
        Assert.Equal("5 -70 105 0", whole.ToString());
    }

    // Their places count along the line, and each has its middle where the line has its own.
    [Fact]
    public void Upright_glyphs_follow_each_other_along_the_line()
    {
        TextRunItem run = Assert.Single(Painted("writing-mode:vertical-rl;text-orientation:upright", "ab").Cast<TextRunItem>());

        Assert.True(run.Context!.IsUpright);
        Assert.Equal([100, 100], run.Advances);
        IReadOnlyList<PageGlyph> glyphs = run.PageFont!.Place(run.Text, run.Context, run.Advances);
        Assert.Equal([2, 3], glyphs.Select(glyph => (int)glyph.Glyph));
        Assert.All(glyphs, glyph => Assert.True(glyph.IsUpright));
        Assert.Equal(glyphs[0].Y, glyphs[1].Y);
        Assert.Equal(100, glyphs[1].X - glyphs[0].X);
    }

    [Fact]
    public void Sideways_text_is_set_as_on_a_line_across()
    {
        TextRunItem run = Assert.Single(Painted("writing-mode:vertical-rl", "ab").Cast<TextRunItem>());

        Assert.Equal([60, 60], run.Advances);
        Assert.Equal([new PageGlyph(2, 0, 0), new PageGlyph(3, 60, 0)], run.PageFont!.Place(run.Text, run.Context, run.Advances));
    }

    // Chrome's own: a pen of a part of the size that is 1/24 at 9 px and 1/32 from 36 px on, and a slant of a quarter.
    [Theory]
    [InlineData("font-weight:700", "0.034 -0.716 0.566 0.016")]
    [InlineData("font-style:italic", "0.05 -0.7 0.725 0")]
    public void A_face_that_is_missing_is_made_of_the_one_there(string style, string expected)
    {
        TextRunItem run = Assert.Single(Painted(style, "a").Cast<TextRunItem>());
        Assert.Equal(60, run.Width);
        var outline = new Bounds();
        run.PageFont!.WriteGlyph(2, outline);
        Assert.Equal(expected, outline.ToString());
    }

    // The pen's edge and the letter under it are filled as one, whichever way the font draws its contours.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bold_that_is_made_has_no_seam(bool isTurned)
    {
        TestFont font = new TestFont { IsTurned = isTurned }.With("ab ", 600);
        TextRunItem run = Assert.Single(Painted("font-weight:700", "a", font).Cast<TextRunItem>());
        PageTextPicture letter = run.PageFont!.DrawShadow([new PageGlyph(2, 0, 0)], 4, new DisplayColor(0, 0, 0, 1), 0)!.Value;
        Assert.Equal([0, 255, 255, 255, 255, 0], new[] { 3f, 4, 6, 30, 56, 57 }.Select(x => AlphaAt(letter, x, -35)));
    }

    [Fact]
    public void A_font_whose_glyphs_take_long_to_draw_is_shown_no_longer()
    {
        string source = new TestFont { Zigzag = 20_000 }
            .With("ab ", 600)
            .DataUri();
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = WebUnitLayout.Measurer(),
                Media = new CssMedia { ViewportWidth = 800, ViewportHeight = 600 },
                MostSlowGlyphs = TimeSpan.Zero,
            },
            host
        );
        page.LoadHtml(
            $"<style>@font-face{{font-family:X;src:url({source})}}</style><p style='font:bold 100px X'>a</p>",
            AppContext.BaseDirectory
        );
        host.RunUntilIdle();
        page.Update();
        host.RunUntilIdle();
        TextRunItem run = Assert.Single(page.Update()!.Items.OfType<TextRunItem>());
        run.PageFont!.WriteGlyph(2, new Bounds());

        run = Assert.Single(page.Update()!.Items.OfType<TextRunItem>());

        Assert.Null(run.PageFont);
        Assert.Equal("Font X is not shown: Its glyphs take too long to draw.", Assert.Single(page.Report.Items).Message);
    }

    [Fact]
    public void Looks_of_one_font_share_their_outlines_over_sizes()
    {
        PageTextFont[] fonts =
        [
            .. Painted("", "a<span style='font-size:50px'>a</span><b>a</b>").Cast<TextRunItem>().Select(run => run.PageFont!),
        ];
        Assert.Equal(3, fonts.Length);
        Assert.Same(fonts[0].Outlines, fonts[1].Outlines);
        Assert.NotSame(fonts[0].Outlines, fonts[2].Outlines);
    }

    [Fact]
    public void An_underline_knows_the_parts_whose_ink_it_leaves_out()
    {
        DecorationItem line = Painted("text-decoration:underline", "abz").OfType<DecorationItem>().First();
        Assert.Equal(["ab", "z"], line.SkippedInk!.Parts.Select(part => part.Text));
        Assert.NotNull(line.SkippedInk.Parts[0].PageFont);
    }

    // The bar of 50 x 70 px under a Gaussian of 5 px: whole in its middle, half at its edge, and 97.7 and 2.3 % two deviations
    // from it.
    [Fact]
    public void A_shadow_is_the_glyphs_shape_in_one_colour_and_blurred()
    {
        TextRunItem run = Assert.Single(Painted("", "a").Cast<TextRunItem>());
        IReadOnlyList<PageGlyph> glyphs = run.PageFont!.Place(run.Text, run.Advances);
        PageTextPicture sharp = run.PageFont.DrawShadow(glyphs, 2, new DisplayColor(1, 0, 0, 0.6f), 0)!.Value;
        Assert.Equal("0 0 153 153", At(sharp, 30, -35));
        Assert.Equal("0 0 0 0", At(sharp, 30, 0.2f));

        PageTextPicture soft = run.PageFont.DrawShadow(glyphs, 2, new DisplayColor(0, 0, 0, 1), 5)!.Value;
        Assert.InRange(soft.Bounds.X, -11, -9.5f);
        Assert.InRange(AlphaAt(soft, 30, -35), 253, 255);
        Assert.InRange(AlphaAt(soft, 5, -35), 119, 136);
        Assert.InRange(AlphaAt(soft, 15, -35), 244, 252);
        Assert.InRange(AlphaAt(soft, -5, -35), 3, 11);
    }

    [Fact]
    public void A_glyph_in_colours_is_drawn_in_them_and_its_shadow_in_one()
    {
        TestFont font = new TestFont { Colored = 'c' }
            .With("a", 600)
            .With("b", 300)
            .With("c", 600);
        TextRunItem run = Assert.Single(Painted("color:rgb(0,0,255)", "ac", font).Cast<TextRunItem>());
        PageTextFont own = run.PageFont!;
        Assert.Equal([false, true], own.Place(run.Text, run.Advances).Select(glyph => own.IsPicture(glyph.Glyph)));
        PageTextPicture picture = own.DrawGlyph(3, 1, run.Color)!.Value;
        Assert.Equal("255 0 0 255", At(picture, 15, -35));
        Assert.Equal("0 0 255 255", At(picture, 45, -35));
        Assert.Equal("0 0 0 0", At(picture, 45, 10));
        PageTextPicture shadow = own.DrawShadow([new PageGlyph(3, 0, 0)], 1, new DisplayColor(0, 1, 0, 1), 0)!.Value;
        Assert.Equal("0 255 0 255", At(shadow, 15, -35));
        Assert.Equal("0 255 0 255", At(shadow, 45, -35));
    }

    [Fact]
    public void A_glyph_whose_layers_are_not_there_shows_nothing()
    {
        TestFont font = new TestFont { Colored = 'c', Layers = 3 }
            .With("a", 600)
            .With("c", 600);
        TextRunItem run = Assert.Single(Painted("color:rgb(0,0,255)", "ac", font).Cast<TextRunItem>());
        PageTextFont own = run.PageFont!;
        IReadOnlyList<PageGlyph> glyphs = own.Place(run.Text, run.Advances);
        Assert.Equal([false, false], glyphs.Select(glyph => own.IsPicture(glyph.Glyph)));
        PageTextPicture shadow = own.DrawShadow(glyphs, 1, new DisplayColor(0, 1, 0, 1), 0)!.Value;
        Assert.Equal("0 255 0 255", At(shadow, 15, -35));
        Assert.Equal("0 0 0 0", At(shadow, 75, -35));
    }

    [Fact]
    public void A_picture_of_text_is_bounded_however_large_it_is_asked_for()
    {
        TextRunItem run = Assert.Single(Painted("font-size:1000px", "a").Cast<TextRunItem>());
        PageGlyph[] far = [new(2, 0, 0), new(2, 1e6f, 0)];
        PageTextPicture shadow = run.PageFont!.DrawShadow(far, 64, new DisplayColor(0, 0, 0, 1), 10)!.Value;
        Assert.InRange(shadow.Width * (long)shadow.Height, 1, 2_200_000);
        Assert.Null(run.PageFont.DrawShadow([], 1, new DisplayColor(0, 0, 0, 1), 1));
        Assert.Null(run.PageFont.DrawShadow([new(1, 0, 0)], float.NaN, new DisplayColor(0, 0, 0, 1), 1));
        Assert.Null(run.PageFont.DrawGlyph(0xFFFF, 1, new DisplayColor(0, 0, 0, 1)));
    }

    private static int AlphaAt(PageTextPicture picture, float x, float y) =>
        int.Parse(At(picture, x, y).Split(' ')[3], System.Globalization.CultureInfo.InvariantCulture);

    // Blue, green, red and alpha of the pixel over a place.
    private static string At(PageTextPicture picture, float x, float y)
    {
        int column = (int)((x - picture.Bounds.X) * picture.Width / picture.Bounds.Width);
        int row = (int)((y - picture.Bounds.Y) * picture.Height / picture.Bounds.Height);
        if (column < 0 || row < 0 || column >= picture.Width || row >= picture.Height)
            return "0 0 0 0";
        return string.Join(' ', picture.Pixels.Skip(4 * (row * picture.Width + column)).Take(4));
    }

    private sealed class Bounds : IGlyphOutlineSink
    {
        private (float Left, float Top, float Right, float Bottom) _all = (1e9f, 1e9f, -1e9f, -1e9f);

        public void MoveTo(float x, float y) =>
            _all = (Math.Min(_all.Left, x), Math.Min(_all.Top, y), Math.Max(_all.Right, x), Math.Max(_all.Bottom, y));

        public void LineTo(float x, float y) => MoveTo(x, y);

        public void QuadraticTo(float controlX, float controlY, float x, float y) => MoveTo(x, y);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) => MoveTo(x, y);

        public void Close() { }

        public override string ToString() =>
            string.Join(
                ' ',
                new[] { _all.Left, _all.Top, _all.Right, _all.Bottom }.Select(edge =>
                    Math.Round(edge, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)
                )
            );
    }
}
