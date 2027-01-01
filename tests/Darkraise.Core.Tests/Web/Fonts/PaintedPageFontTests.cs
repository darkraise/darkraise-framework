using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Text.Fonts;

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
