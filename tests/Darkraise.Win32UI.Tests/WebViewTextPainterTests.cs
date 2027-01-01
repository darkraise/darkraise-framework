using System.Numerics;
using Darkraise.Css;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using static Darkraise.Win32UI.Tests.WebViewPainting;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Tests;

public sealed class WebViewTextPainterTests
{
    [Theory]
    [InlineData(DecorationLineStyle.Dashed, 1, 3, 1.97f)]
    [InlineData(DecorationLineStyle.Dotted, 1, 1, 1)]
    [InlineData(DecorationLineStyle.Dotted, 4, 0, 1.998f)]
    public void Dashed_and_dotted_lines_under_text_have_chromes_dashes(
        DecorationLineStyle style,
        float height,
        float dash,
        float gap
    )
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new DecorationItem(null, new DisplayRect(10, 40, 172, height), style, Rgb(0, 0, 255))
        );

        (float drawn, float between, _) = Assert.Single(context.Dashes).Describe();
        Near(dash, drawn);
        Near(gap, between);
        Near(40 + height / 2, Assert.Single(context.Rects, r => r.Color == Blue).Y);
    }

    [Fact]
    public void A_run_is_shaped_in_its_measured_font_with_the_layout_advances_and_drawn_on_its_baseline()
    {
        using var page = new Page("<p id=a style='margin:0;font-size:20px;font-weight:700;color:rgb(0,128,0)'>Hello world</p>");

        RecordingDrawingContext context = page.Paint();

        TextRunItem run = page.List.Items.OfType<TextRunItem>().Single();
        RecordingDrawingContext.RecordedShape shape = Assert.Single(context.Shapes);
        Assert.Equal(
            ("Hello world", "WebBox", 20f, 700 << 16 | 1 << 12),
            (shape.Text, shape.FontFamily, shape.EmSize, shape.FontStyle)
        );
        Assert.Equal(run.Advances, shape.Clusters.Select(c => c.Advance));
        RecordingDrawingContext.RecordedGlyphs glyphs = Assert.Single(context.ShapedDraws);
        Assert.Equal(("Hello world", new Color(0, 128, 0)), (glyphs.Text, glyphs.Color));
        Near(run.X, glyphs.X);
        Near(run.Baseline, glyphs.Baseline);
    }

    [Fact]
    public void Two_weights_of_one_size_are_each_shaped_in_their_own()
    {
        using var page = new Page("<p style='margin:0;font-size:14px'><b>bold</b> plain</p>");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal([700 << 16 | 1 << 12, 400 << 16 | 1 << 12], context.Shapes.Select(shape => shape.FontStyle));
    }

    [Theory]
    [InlineData(1f, 0.4f, 0f, 16f)]
    [InlineData(1f, 0.6f, 1f, 17f)]
    [InlineData(1.5f, 0.6f, 1f, 25f)]
    public void Boxes_and_baselines_are_drawn_on_device_pixels(float zoom, float offset, float top, float baseline)
    {
        using var page = new Page(
            FormattableString.Invariant(
                $"<p id=a style='position:absolute;left:0;top:{offset}px;margin:0;font-size:20px;line-height:20px;background:rgb(255,0,0)'>a</p>"
            )
        );

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { Zoom = zoom });

        Near(top, Assert.Single(context.Rects, r => r.Color == Red).Y);
        Near(baseline, Assert.Single(context.ShapedDraws).Baseline);
    }

    // Chrome 159 rounds the baseline, 16 px down, in the group and then on the screen; one off the axes it leaves there. A
    // slant of the letters alone leaves it on them.
    [Theory]
    [InlineData("translateY(.3px)", 0, 1, 0, 16)]
    [InlineData("translateY(.5px)", 0, 1, 0, 17)]
    [InlineData("translateY(.3px)", 0.3f, 1, 0, 16)]
    [InlineData("translateY(-2px)", 0, 1.25f, 0, 18)]
    [InlineData("scale(1.1)", 0, 1, 0, 18)]
    [InlineData("translate(100.4px,0) rotate(90deg)", 0, 1, 84, 0)]
    [InlineData("translate(100px,0) rotate(30deg)", 0, 1, 92, 13.86f)]
    [InlineData("translateY(.3px) skewX(-10deg)", 0, 1, -2.77f, 16)]
    [InlineData("translateY(.5px) skewX(-10deg)", 0, 1, -2.91f, 17)]
    [InlineData("translateY(.3px) skewX(-60deg)", 0, 1, -27.19f, 16)]
    [InlineData("translateY(.3px) skewY(1deg)", 0, 1, 0, 16.3f)]
    public void The_baseline_of_text_in_a_group_is_on_a_whole_pixel_of_the_screen(
        string transform,
        float top,
        float zoom,
        float x,
        float y
    )
    {
        using var page = new Page(
            FormattableString.Invariant(
                $"<p style='position:absolute;left:0;top:{top}px;margin:0;font-size:20px;line-height:20px;transform-origin:0 0;transform:{transform}'>a</p>"
            )
        );

        RecordingDrawingContext.RecordedGlyphs glyphs = Assert.Single(
            page.Paint(new WebPaintOptions { Zoom = zoom }).ShapedDraws
        );

        Near(x, glyphs.X);
        Near(y, glyphs.Baseline);
    }

    [Theory]
    [InlineData("0 .3px", 16)]
    [InlineData("0 .6px", 17)]
    [InlineData("0 .3px 2px", 16)]
    public void A_text_shadow_is_offset_from_the_rounded_baseline(string shadow, float baseline)
    {
        using var page = new Page(
            $"<p style='position:absolute;left:0;top:.45px;margin:0;font-size:20px;line-height:20px;text-shadow:{shadow} rgb(255,0,0)'>a</p>"
        );

        Near(baseline, page.Paint().ShapedDraws[0].Baseline);
    }

    // Chromium 159 draws the shadow of an underline .3 px below it here, in 70, 100 and 30 % of three rows, and at 125 % a
    // pixel of the page below it, in 75, 100 and 25 %.
    [Theory]
    [InlineData(1, 38.45f, 0.3f, 38, 38.3f)]
    [InlineData(1.25f, 30, 1, 38, 39.25f)]
    public void The_shadow_of_a_line_under_text_is_offset_from_the_rounded_line(
        float zoom,
        float y,
        float offset,
        float line,
        float shadow
    )
    {
        RecordingDrawingContext context = PaintItems(
            new WebPaintOptions { Zoom = zoom },
            new DecorationItem(null, new DisplayRect(10, y, 100, 2), DecorationLineStyle.Solid, Rgb(0, 0, 255))
            {
                Shadows = [new TextShadow(0, offset, 0, Rgb(255, 0, 0))],
            }
        );

        Near(shadow, Assert.Single(context.Rects, r => r.Color == Red).Y);
        Near(line, Assert.Single(context.Rects, r => r.Color == Blue).Y);
    }

    // In Chromium 159 the foot of an H half a pixel down is on a whole row up to 256 px, the scale of its group counted, and
    // covers half a row from 257 px on.
    [Theory]
    [InlineData(256, "translateY(.5px)", 0)]
    [InlineData(257, "translateY(.5px)", 0.5f)]
    [InlineData(128, "translateY(.5px) scale(2)", 0)]
    [InlineData(130, "translateY(.5px) scale(2)", 0.5f)]
    public void The_baseline_of_very_large_text_moves_by_fractions_of_a_pixel(int size, string transform, float fraction)
    {
        using var page = new Page(
            $"<p style='margin:0;font-size:{size}px;line-height:1;transform-origin:0 0;transform:{transform}'>H</p>"
        );

        float baseline = Assert.Single(page.Paint().ShapedDraws).Baseline;

        Near(fraction, Math.Abs(baseline - MathF.Round(baseline)));
    }

    [Theory]
    [InlineData(6, 0.25)]
    [InlineData(9, 0.375)]
    [InlineData(14, 0.5563)]
    [InlineData(22, 0.8063)]
    [InlineData(36, 1.125)]
    [InlineData(72, 2.25)]
    public void Synthetic_bold_strokes_a_glyph_as_wide_as_chrome_does(float size, float width) =>
        Assert.Equal(width, ShapedText.SyntheticBoldWidth(size), 0.001f);

    // Measured in Windows Chrome: the coverage it draws where a glyph's edge covers 0.38 of a pixel, by text colour.
    [Theory]
    [InlineData(228, 231, 237, 0.55)]
    [InlineData(162, 168, 156, 0.5)]
    [InlineData(102, 112, 133, 0.38)]
    [InlineData(17, 24, 39, 0.38)]
    public void Light_text_gets_fuller_edges_as_chromes_gamma_gives_it(byte red, byte green, byte blue, float coverage)
    {
        float lift = ShapedText.EdgeLift(new Color(red, green, blue));

        Assert.Equal(coverage, 0.38f + lift * 0.38f * (1 - 0.38f), 0.06f);
    }

    [Fact]
    public void A_run_past_the_shaping_limit_is_shaped_in_pieces_that_continue_its_advance()
    {
        string text = new('a', ShapedText.MaximumTextLength + 100);
        using var page = new Page($"<p style='margin:0;white-space:nowrap'>{text}</p>");

        RecordingDrawingContext context = page.Paint();

        TextRunItem run = page.List.Items.OfType<TextRunItem>().Single();
        Assert.Equal([ShapedText.MaximumTextLength, 100], context.Shapes.Select(s => s.Text.Length));
        float first = context.Shapes[0].Clusters.Sum(c => c.Advance);
        Assert.Equal(2, context.ShapedDraws.Count);
        Near(run.X + first, context.ShapedDraws[1].X);
    }

    [Fact]
    public void Text_shadows_are_drawn_under_the_text_the_last_one_first()
    {
        using var page = new Page(
            "<p style='margin:0;color:rgb(0,0,0);text-shadow:1px 2px rgb(255,0,0), 3px 4px rgb(0,0,255)'>Shade</p>"
        );

        RecordingDrawingContext context = page.Paint();

        TextRunItem run = page.List.Items.OfType<TextRunItem>().Single();
        Assert.Equal([Blue, Red, Color.Black], context.ShapedDraws.Select(d => d.Color));
        Near(run.X + 3, context.ShapedDraws[0].X);
        Near(run.Baseline + 4, context.ShapedDraws[0].Baseline);
        Near(run.X + 1, context.ShapedDraws[1].X);
    }

    [Fact]
    public void A_blurred_text_shadow_keeps_its_offset_and_a_blur_too_small_to_see_is_left_out()
    {
        using var page = new Page(
            "<p style='margin:0;color:rgb(0,0,0);text-shadow:10px 20px 8px rgb(255,0,0), 0 0 0.1px rgb(0,0,255)'>Glow</p>"
        );

        RecordingDrawingContext context = page.Paint();

        TextRunItem run = page.List.Items.OfType<TextRunItem>().Single();
        Assert.Equal([Blue, Red, Color.Black], context.ShapedDraws.Select(draw => draw.Color));
        // Half the blur is the standard deviation.
        Assert.Equal([null, 4f, null], context.ShapedDraws.Select(draw => draw.Deviation));
        Near(run.X + 10, context.ShapedDraws[1].X);
        Near(run.Baseline + 20, context.ShapedDraws[1].Baseline);
    }

    [Theory]
    [InlineData("0 0 5px rgb(0,255,0)", 2.5f)]
    [InlineData("0 0 40px rgb(0,255,255)", 20f)]
    public void A_blurred_text_shadow_is_drawn_once_however_wide_it_is(string shadow, float deviation)
    {
        using var page = new Page($"<p style='margin:0;text-shadow:{shadow}'>Glow</p>");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal([deviation, null], context.ShapedDraws.Select(draw => draw.Deviation));
    }

    [Theory]
    [InlineData("\U0001F600", 0f)]
    [InlineData("Plain", null)]
    public void The_sharp_shadow_of_an_emoji_is_its_shape_alone(string text, float? deviation)
    {
        using var page = new Page($"<p style='margin:0;text-shadow:0 0 0 rgb(85,85,85)'>{text}</p>");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal([deviation, null], context.ShapedDraws.Select(draw => draw.Deviation));
    }

    [Fact]
    public void Letters_keep_their_shape_where_their_spacing_widens_them()
    {
        using var page = new Page("<p style='margin:0;letter-spacing:5px'>ab</p>");

        RecordingDrawingContext context = page.Paint();

        Assert.All(Assert.Single(context.Shapes).Clusters, cluster => Assert.True(cluster.KeepsShape));
    }

    [Fact]
    public void Letter_spacing_wider_than_the_shaper_takes_is_shaped_in_pieces_it_does_take()
    {
        using var page = new Page("<p style='margin:0;white-space:nowrap;letter-spacing:9000000px'>abc</p>");

        RecordingDrawingContext context = page.Paint();

        Assert.NotEmpty(context.Shapes);
        Assert.All(
            context.Shapes,
            shape => Assert.InRange(shape.Clusters.Sum(cluster => (double)cluster.Advance), 0, 16_777_216)
        );
    }

    [Fact]
    public void Page_text_and_its_shadows_are_drawn_as_outlines_at_their_positions()
    {
        using var page = new Page("<p style='margin:0;text-shadow:1px 2px rgb(255,0,0)'>Shade</p>");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(2, context.ShapedDraws.Count);
        Assert.All(context.ShapedDraws, draw => Assert.True(draw.Outlined));
    }

    [Fact]
    public void Characters_the_shaper_refuses_become_spaces_and_negative_advances_carry_into_the_next()
    {
        IWebTextMeasurer measurer = Measurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["WebBox"], 16));
        var run = new TextRunItem(null, "a\u0001\u2028b\uD800", font, 10, 50, [5, -2, 5, 5, 5], new DisplayColor(0, 0, 0, 1));
        var context = new RecordingDrawingContext();
        using var painter = new DisplayListPainter(measurer);

        painter.Paint(context, new DisplayList([run], [], 400, 300), null, new WebPaintOptions());

        RecordingDrawingContext.RecordedShape shape = Assert.Single(context.Shapes);
        Assert.Equal("a  b\uFFFD", shape.Text);
        Assert.Equal([5f, 0f, 3f, 5f, 5f], shape.Clusters.Select(c => c.Advance));
    }

    private static TextRunItem Run(string text, float[] advances, TextRunContext? context)
    {
        FontHandle font = Measurer().ResolveFont(new FontQuery(["WebBox"], 16));
        return new TextRunItem(null, text, font, 10, 50, advances, new DisplayColor(0, 0, 0, 1)) { Context = context };
    }

    private static RecordingDrawingContext PaintRuns(params DisplayItem[] items)
    {
        IWebTextMeasurer measurer = Measurer();
        measurer.ResolveFont(new FontQuery(["WebBox"], 16));
        var context = new RecordingDrawingContext();
        using var painter = new DisplayListPainter(measurer);
        painter.Paint(context, new DisplayList(items, [], 400, 300), null, new WebPaintOptions());
        return context;
    }

    [Fact]
    public void A_page_from_right_to_left_has_its_runs_shaped_in_their_context()
    {
        using var page = new Page("<p dir=rtl style='margin:0;font-size:20px'>\u05D0\u05D1 (ab)</p>");

        RecordingDrawingContext context = page.Paint();

        TextRunItem[] runs = [.. page.List.Items.OfType<TextRunItem>()];
        Assert.Contains(runs, run => run.Context is { IsRightToLeft: true });
        Assert.Contains(runs, run => run.Context is null);
        Assert.Equal(runs.Select(run => (run.Text, run.Context)), context.Shapes.Select(shape => (shape.Text, shape.Context)));
        Assert.Equal(runs.Select(run => run.X), context.ShapedDraws.Select(draw => draw.X));
    }

    [Fact]
    public void A_run_is_kept_for_its_context_alone()
    {
        var right = new TextRunContext { IsRightToLeft = true };
        float[] advances = [16, 16];

        RecordingDrawingContext context = PaintRuns(
            Run("()", advances, null),
            Run("()", advances, right),
            Run("()", advances, right with { After = "\u0628" }),
            Run("()", advances, right with { Before = "" }),
            Run("()", advances, null)
        );

        Assert.Equal([null, right, right with { After = "\u0628" }], context.Shapes.Select(shape => shape.Context));
        Assert.Equal(5, context.ShapedDraws.Count);
    }

    // The outlines, which a line under the text is cut around, are kept as the shapes are.
    [Fact]
    public void A_line_is_cut_around_the_letters_of_its_runs_context()
    {
        var measurer = new ContextOutlines(Measurer());
        measurer.ResolveFont(new FontQuery(["WebBox"], 16));
        DecorationItem Line(TextRunContext? context) =>
            new(null, new DisplayRect(10, 52, 32, 2), DecorationLineStyle.Solid, Rgb(0, 0, 255))
            {
                SkippedInk = Run("()", [16, 16], context),
            };
        var right = new TextRunContext { IsRightToLeft = true };
        using var painter = new DisplayListPainter(measurer);

        painter.Paint(
            new RecordingDrawingContext(),
            new DisplayList([Line(null), Line(right), Line(null), Line(right)], [], 400, 300),
            null,
            new WebPaintOptions()
        );

        Assert.Equal([null, right], measurer.Asked);
    }

    private sealed class ContextOutlines(IWebTextMeasurer inner) : IWebTextMeasurer
    {
        internal List<TextRunContext?> Asked { get; } = [];

        public FontHandle ResolveFont(FontQuery query) => inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => inner.GetMetrics(font);

        public WebTextFont FontOf(FontHandle font) => inner.FontOf(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            inner.MeasureRun(font, text, caretOffsets, out metrics);

        public bool TryWriteOutline(
            FontHandle font,
            string text,
            TextRunContext? context,
            IReadOnlyList<float> advances,
            IGlyphOutlineSink sink
        )
        {
            Asked.Add(context);
            return true;
        }
    }

    [Fact]
    public void The_pieces_of_a_long_run_from_right_to_left_follow_from_its_right_end()
    {
        string text = new string('\u0628', ShapedText.MaximumTextLength) + "\u062A\u062B\u062C";
        var whole = new TextRunContext
        {
            IsRightToLeft = true,
            Before = "\u062D",
            After = "\u062E",
        };

        RecordingDrawingContext context = PaintRuns(Run(text, [.. Enumerable.Repeat(0.05f, text.Length)], whole));

        Assert.Equal([ShapedText.MaximumTextLength, 3], context.Shapes.Select(shape => shape.Text.Length));
        Near(10 + 0.15f, context.ShapedDraws[0].X);
        Near(10, context.ShapedDraws[1].X);
        // Each piece goes on in the other one.
        Assert.Equal(
            [whole with { After = "\u062A\u062B\u062C" }, whole with { Before = "\u0628\u0628\u0628\u0628\u0628" }],
            context.Shapes.Select(shape => shape.Context)
        );
    }

    // The first letter begins at the right edge, which the advances make together, a negative one at the end too.
    [Fact]
    public void A_run_from_right_to_left_ends_at_the_right_of_its_advances()
    {
        var right = new TextRunContext { IsRightToLeft = true };

        RecordingDrawingContext context = PaintRuns(
            Run("\u05D0\u0001\u202C\u05D1", [5, 5, 5, 5], right),
            Run("\u05D0\u05D1", [10, -4], right)
        );

        Assert.Equal("\u05D0\u200B\u200B\u05D1", context.Shapes[0].Text);
        Near(10, context.ShapedDraws[0].X);
        Assert.Equal([10f, 0], context.Shapes[1].Clusters.Select(cluster => cluster.Advance));
        Near(6, context.ShapedDraws[1].X);
    }
}
