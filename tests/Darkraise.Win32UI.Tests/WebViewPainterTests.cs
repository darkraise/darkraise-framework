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

public sealed class WebViewPainterTests
{
    private static RecordingDrawingContext PaintAt(double deviceScale, string html)
    {
        using var page = new Page(html);
        page.Web.SetViewport(400, 300, deviceScale: deviceScale);
        page.Web.Update();
        return page.Paint(new WebPaintOptions { DeviceScale = (float)deviceScale });
    }

    // Compares places and lengths, one after the other, in device pixels.
    private static void NearSpans(float[] expected, double deviceScale, IEnumerable<(float Start, float Length)> actual)
    {
        float[] spans = [.. actual.SelectMany(span => new[] { span.Start, span.Length })];
        Assert.Equal(expected.Length, spans.Length);
        for (int i = 0; i < spans.Length; i++)
            Near(expected[i], spans[i] * (float)deviceScale);
    }

    [Fact]
    public void The_canvas_and_a_fill_are_drawn_at_their_boxes_scaled_by_the_zoom()
    {
        using var page = new Page(
            "<div id=a style='position:absolute;left:10px;top:20px;width:100px;height:50px;background:rgb(255,0,0)'></div>"
        );

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { Zoom = 2 });

        RecordingDrawingContext.RecordedRect canvas = context.Rects[0];
        Assert.Equal(("FillRectangle", Color.White), (canvas.Op, canvas.Color));
        NearRect(new DisplayRect(0, 0, 800, 600), canvas);
        RecordingDrawingContext.RecordedRect red = Assert.Single(context.Rects, r => r.Color == Red);
        Assert.Equal("FillRectangle", red.Op);
        NearRect(new DisplayRect(20, 40, 200, 100), red);
    }

    [Fact]
    public void Round_corners_fill_as_rounded_rectangles_and_elliptical_ones_as_paths()
    {
        using var page = new Page(
            "<div id=a style='width:100px;height:40px;border-radius:8px;background:rgb(255,0,0)'></div>"
                + "<div id=b style='width:100px;height:40px;border-radius:20px / 10px;background:rgb(0,0,255)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect round = Assert.Single(context.Rects, r => r.Color == Red);
        Assert.Equal(("FillRoundedRect", 8f), (round.Op, round.Radius));
        RecordingDrawingContext.RecordedRect elliptical = Assert.Single(context.Rects, r => r.Color == Blue);
        Assert.Equal("FillPath", elliptical.Op);
        NearRect(page.Item<FillItem>("b").Bounds, elliptical);
    }

    [Fact]
    public void A_uniform_solid_border_is_one_stroke_inside_the_border_box()
    {
        using var page = new Page("<div id=a style='width:100px;height:40px;border:3px solid rgb(0,0,255)'></div>");

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect stroke = Assert.Single(context.Rects, r => r.Color == Blue);
        Assert.Equal(("DrawRectangle", 3f), (stroke.Op, stroke.Thickness));
        NearRect(page.Item<BorderItem>("a").Bounds, stroke);
    }

    // Chrome 150 draws a side over the whole of a corner that a later one covers as far as their mitre: where the mitre cuts a
    // pixel only the two colours mix, and nothing under the box shows.
    [Fact]
    public void Sides_of_different_colours_cover_the_corners_they_share_in_side_order()
    {
        using var page = new Page(
            "<div style='width:100px;height:40px;border:4px solid;"
                + "border-color:rgb(255,0,0) rgb(0,255,0) rgb(0,0,255) rgb(255,255,0)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        Color[] colors = [Red, new Color(0, 255, 0), Blue, new Color(255, 255, 0)];
        Assert.Equal(colors, context.Rects.Where(r => r.Op == "FillPath").Select(r => r.Color));
        (float X, float Y)[][] sides =
        [
            [(0, 0), (108, 0), (108, 4), (0, 4)],
            [(108, 0), (108, 48), (104, 48), (104, 4)],
            [(108, 48), (0, 48), (0, 44), (104, 44)],
            [(0, 48), (0, 0), (4, 4), (4, 44)],
        ];
        for (int side = 0; side < 4; side++)
            Assert.Equal(sides[side], context.PathPoints[side]);
    }

    // The same with corners that are round outside alone, as those of a pie drawn with borders.
    [Fact]
    public void Sides_with_square_inner_corners_cover_the_corners_they_share_on_a_round_box_too()
    {
        using var page = new Page(
            "<div style='width:0;height:0;border:40px solid;"
                + "border-color:rgb(255,0,0) rgb(0,255,0) rgb(0,0,255) rgb(255,255,0);border-radius:50%'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        (float X, float Y)[] first = [(0, 0), (80, 0), (80, 40), (0, 40)];
        (float X, float Y)[] last = [(0, 80), (0, 0), (40, 40), (40, 40)];
        Assert.Equal(4, context.ClipPathPoints.Count);
        Assert.Equal(first, context.ClipPathPoints[0]);
        Assert.Equal(last, context.ClipPathPoints[3]);
    }

    [Fact]
    public void An_opaque_side_covers_the_ends_of_the_translucent_ones_beside_it()
    {
        using var page = new Page(
            "<div style='box-sizing:border-box;width:100px;height:80px;border:10px solid rgba(255,0,0,.5);"
                + "border-left-color:rgb(0,0,255)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        (float X, float Y)[] under = [(0, 0), (100, 0), (100, 80), (0, 80), (0, 70), (90, 70), (90, 10), (0, 10)];
        (float X, float Y)[] over = [(0, 80), (0, 0), (10, 10), (10, 70)];
        Assert.Equal(under, context.PathPoints[0]);
        Assert.Equal(over, context.PathPoints[1]);
        Assert.Empty(context.OpacityPushes);
    }

    // Chrome 150 blends such sides with the page as one picture: a corner two of them fill is no darker than the rest.
    [Fact]
    public void Sides_of_one_opacity_are_drawn_opaque_into_one_group()
    {
        const string box = "box-sizing:border-box;width:100px;height:80px;";
        using var dashed = new Page($"<div style='{box}border:10px dashed rgba(0,0,0,.5)'></div>");
        using var mixed = new Page(
            $"<div style='{box}border:10px solid;border-color:rgba(255,0,0,.5) rgba(0,0,255,.5) rgb(0,0,0)'></div>"
        );

        RecordingDrawingContext lines = dashed.Paint();
        RecordingDrawingContext sides = mixed.Paint();

        var black = new Color(0, 0, 0);
        Near(0.5f, Assert.Single(lines.OpacityPushes));
        Assert.Equal([black, black, black, black], Drawn(lines, "StrokePath", isInGroup: true));
        Assert.Empty(lines.PathClips);
        Near(0.5f, Assert.Single(sides.OpacityPushes));
        Assert.Equal([Red, Blue, Blue], Drawn(sides, "FillPath", isInGroup: true));
        Assert.Equal([black], Drawn(sides, "FillPath", isInGroup: false));

        static IEnumerable<Color> Drawn(RecordingDrawingContext context, string op, bool isInGroup) =>
            context
                .Rects.Where(r => r.Op == op && r.Sequence < Assert.Single(context.OpacityPopSequences) == isInGroup)
                .Select(r => r.Color);
    }

    // Around a corner the outer shade of a ridge goes on under the inner one and would show through it. As Chrome 150 does,
    // that is so only for a side that meets none of its opacity and covers no fainter one.
    [Theory]
    [InlineData("6px ridge;border-color:#000 rgba(30,60,200,.5) rgba(30,60,200,.5) #147828;border-radius:4px", 2)]
    [InlineData(
        "4px groove rgba(200,30,30,.5);border-left:1px ridge rgba(20,120,40,.3);border-right:1px ridge rgba(20,120,40,.3);"
            + "border-radius:6px",
        4
    )]
    [InlineData("6px ridge #000;border-right-color:rgba(30,60,200,.5);border-radius:4px", 0)]
    [InlineData("6px ridge;border-color:#000 rgba(30,60,200,.5) rgba(30,60,200,.5) #147828", 0)]
    public void The_shades_of_translucent_sides_around_a_corner_are_drawn_opaque_into_one_group(string border, int fills)
    {
        using var page = new Page($"<div style='width:100px;height:80px;border:{border}'></div>");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(Enumerable.Repeat(0.5f, Math.Sign(fills)), context.OpacityPushes.Select(o => MathF.Round(o, 2)));
        int end = context.OpacityPopSequences.FirstOrDefault();
        Assert.Equal(
            Enumerable.Repeat((byte)255, fills),
            context.Rects.Where(r => r.Op == "FillPath" && r.Sequence < end).Select(r => r.Color.A)
        );
    }

    // A line along the middle of a border is square at a corner no larger than half its width, where Chrome's border is round
    // outside, so those borders are rings.
    [Theory]
    [InlineData("10px solid rgb(255,0,0);border-radius:4px", "FillPath")]
    [InlineData("10px solid rgb(255,0,0);border-radius:20px 20px 4px 20px", "FillPath")]
    [InlineData("10px solid rgb(255,0,0);border-radius:20px/12px", "FillPath")]
    [InlineData("10px solid rgb(255,0,0);border-radius:5px", "FillPath")]
    [InlineData("10px solid rgb(255,0,0);border-radius:6px", "DrawRoundedRect")]
    [InlineData("10px solid rgb(255,0,0);border-radius:20px 20px 0 0", "StrokePath")]
    public void A_round_border_is_a_line_where_its_corners_leave_room_for_one(string border, string op)
    {
        using var page = new Page($"<div style='width:100px;height:80px;border:{border}'></div>");

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(op, Assert.Single(context.Rects, r => r.Color == Red).Op);
    }

    // A group is as large as the clip around it, which without one of its own would be the window.
    [Fact]
    public void The_group_of_a_round_borders_sides_is_no_larger_than_the_box()
    {
        using var page = new Page(
            "<div style='width:100px;height:80px;border:10px solid;border-radius:20px;"
                + "border-color:rgba(255,0,0,.5) rgba(0,0,255,.5)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        Near(0.5f, Assert.Single(context.OpacityPushes));
        Assert.Contains((-1f, -1f, 122f, 102f), context.ClipsF.Select(clip => (clip.X, clip.Y, clip.W, clip.H)));
        Assert.Equal(0, context.ClipDepth);
    }

    // Chrome 150 lets lines of one colour run on to the corner of the box, and one that a solid side is to cover. It cuts the
    // others on the mitre, also beside a transparent side.
    [Theory]
    [InlineData("border-color:rgb(255,0,0) rgb(0,0,255)", 4)]
    [InlineData("border-left-color:transparent", 2)]
    [InlineData("border-left:10px solid rgb(0,0,255)", 0)]
    [InlineData("border-width:10px 0;border-bottom-color:rgb(0,0,255)", 0)]
    public void A_dashed_side_is_cut_where_it_meets_an_unlike_one_on_the_mitre(string unlike, int cut)
    {
        using var page = new Page(
            $"<div style='box-sizing:border-box;width:100px;height:80px;border:10px dashed rgb(255,0,0);{unlike}'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(cut, context.PathClips.Count);
        // The top side's mitre with the left one ends at the inner corner.
        Assert.All(context.ClipPathPoints.Take(1), points => Assert.Contains((10f, 10f), points));
        Assert.Equal(0, context.ClipDepth);
    }

    // Chrome's picture of each: like sides are one ring around the corners, and an unlike one is its part of the ring as far
    // as the mitres through the inner corners.
    [Fact]
    public void A_round_border_with_one_unlike_side_follows_its_corners()
    {
        using var page = new Page(
            "<div style='box-sizing:border-box;width:80px;height:80px;border:1px solid rgb(0,0,255);"
                + "border-left:4px solid rgb(255,0,0);border-radius:12px'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect[] rings = [.. context.Rects.Where(r => r.Op == "FillPath")];
        Assert.Equal([Blue, Red], rings.Select(ring => ring.Color));
        // The inner edge's straight top starts after a corner 8 px wide and 11 px high.
        Assert.All(context.PathPoints, points => Assert.Contains((12f, 1f), points));
        Assert.Equal(2, context.PathClips.Count);
        NearRect(new DisplayRect(0, 0, 80, 80), context.PathClips[0]);
        NearRect(new DisplayRect(0, 0, 10.77f, 80), context.PathClips[1]);
        Assert.Equal(0, context.ClipDepth);
    }

    [Theory]
    [InlineData("border:1px solid rgb(0,0,255);border-left-width:4px")]
    [InlineData("border:1px solid rgb(0,0,255);border-left-width:4px;border-radius:12px")]
    [InlineData("border:solid rgb(0,0,255);border-width:4px 0;border-radius:12px")]
    public void Solid_sides_of_one_colour_are_one_fill_without_seams(string border)
    {
        using var page = new Page($"<div style='box-sizing:border-box;width:80px;height:80px;{border}'></div>");

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect ring = Assert.Single(context.Rects, r => r.Color == Blue);
        Assert.Equal("FillPath", ring.Op);
        NearRect(new DisplayRect(0, 0, 80, 80), ring);
        Assert.Empty(context.PathClips);
        Assert.Empty(context.RoundedClips);
    }

    [Fact]
    public void A_transparent_side_keeps_its_corners()
    {
        using var ring = new Page(
            "<div style='box-sizing:border-box;width:40px;height:40px;border:4px solid transparent;"
                + "border-top-color:rgb(0,0,255);border-radius:50%'></div>"
        );
        using var triangle = new Page(
            "<div style='width:0;height:0;border:10px solid transparent;border-bottom-color:rgb(0,0,255)'></div>"
        );

        RecordingDrawingContext spinner = ring.Paint();
        RecordingDrawingContext arrow = triangle.Paint();

        Assert.Single(spinner.Rects, r => r.Color == Blue);
        NearRect(new DisplayRect(0, 0, 40, 12), Assert.Single(spinner.PathClips));
        (float X, float Y)[] tip = [(20, 20), (0, 20), (10, 10), (10, 10)];
        Assert.Equal(tip, Assert.Single(arrow.PathPoints));
    }

    [Fact]
    public void A_dashed_side_beside_a_thinner_one_stays_inside_the_ring()
    {
        using var page = new Page(
            "<div style='box-sizing:border-box;width:80px;height:80px;border:1px solid rgb(255,0,0);"
                + "border-left:4px dashed rgb(0,0,255);border-radius:12px'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect line = Assert.Single(context.Rects, r => r.Color == Blue);
        Assert.Equal(("StrokePath", 4f), (line.Op, line.Thickness));
        NearRect(new DisplayRect(2, 0.5f, 77.5f, 79), line);
        // The dashed side's mitres, the ring around it, and the mitres of the others, which are drawn after it.
        Assert.Equal([10.77f, 80f, 80f], context.PathClips.Select(clip => MathF.Round(clip.W, 2)));
    }

    // Three device pixels are 2.4 CSS pixels here; Chrome draws thinner double lines as one and dashes them longer.
    [Fact]
    public void A_lines_look_goes_by_its_width_in_device_pixels()
    {
        using var page = new Page(
            "<div style='width:100px;border-top:3px double rgb(0,0,255);border-bottom:3px dashed rgb(255,0,0)'></div>"
        );
        page.Web.SetViewport(400, 300, deviceScale: 1.25);
        page.Web.Update();

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { DeviceScale = 1.25f });

        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Color == Blue)];
        Assert.Equal(2, lines.Length);
        NearRect(new DisplayRect(0, 0, 100, 0.8f), lines[0]);
        NearRect(new DisplayRect(0, 1.6f, 100, 0.8f), lines[1]);
        Near(2, Assert.Single(context.Dashes).Describe().Dash);
    }

    // Chrome 150's stripes, from the top of the box: a line of a double side is a third of it, rounded, and an odd pixel goes to
    // the upper half of a groove.
    [Theory]
    [InlineData(1, "border-top:4px double", new[] { 0f, 1, 3, 1 })]
    [InlineData(1, "border-top:5px double", new[] { 0f, 2, 3, 2 })]
    [InlineData(1.25, "border-top:4px double", new[] { 0f, 2, 3, 2 })]
    [InlineData(1, "border-top:3px groove", new[] { 0f, 2, 2, 1 })]
    [InlineData(1, "border-bottom:3px groove", new[] { 12f, 1, 10, 2 })]
    public void The_stripes_of_a_side_are_whole_device_pixels(double deviceScale, string border, float[] stripes)
    {
        RecordingDrawingContext context = PaintAt(deviceScale, $"<div style='height:10px;{border} rgb(255,0,0)'></div>");

        NearSpans(stripes, deviceScale, context.Rects.Where(r => r.Op == "FillPath").Select(r => (r.Y, r.H)));
    }

    // The outer line of the double border ends a pixel in, and the inner half of the groove starts there: Chrome 150 gives an
    // odd pixel to that half on a round box.
    [Theory]
    [InlineData("4px double", 0)]
    [InlineData("3px groove", 1)]
    public void The_stripes_around_round_corners_are_whole_pixels_too(string border, int fill)
    {
        using var page = new Page($"<div style='width:100px;height:80px;border:{border} rgb(0,0,255);border-radius:20px'></div>");

        RecordingDrawingContext context = page.Paint();

        Assert.Contains((20f, 1f), context.PathPoints[fill]);
    }

    // In Chrome 150 the page shows only on the mitres between a dark side and a light one: those of one shade are one ring
    // around their corner, and the outer shade goes on under the inner one.
    [Fact]
    public void A_round_groove_has_no_seams_between_its_like_sides_and_its_halves()
    {
        using var page = new Page(
            "<div style='width:100px;height:80px;border:4px groove rgb(255,0,0);border-radius:20px'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        var dark = new Color(0xAB, 0, 0);
        Assert.Equal([Red, dark, dark, Red], context.Rects.Where(r => r.Op == "FillPath").Select(r => r.Color));
        Assert.Equal(2, context.PathClips.Count);
        // Each fill reaches the inner edge of the border.
        Assert.All(context.PathPoints, points => Assert.Contains((20f, 4f), points));
    }

    [Theory]
    [InlineData("2px double", 2)]
    [InlineData("1px groove", 1)]
    [InlineData("1px ridge", 1)]
    public void A_side_too_thin_for_two_lines_or_shades_is_solid_in_its_own_colour(string border, float width)
    {
        using var page = new Page($"<div style='height:10px;border-top:{border} rgb(255,0,0)'></div>");

        RecordingDrawingContext.RecordedRect side = Assert.Single(page.Paint().Rects, r => r.Op == "FillPath");

        Assert.Equal((Red, width), (side.Color, side.H));
    }

    // The first box's 112 px are the sum of two borders of 2.4 px and the 107.2 px between them. The second box starts at
    // 192.5 device pixels, which Chrome 150 draws at 193.
    [Fact]
    public void A_box_that_starts_on_half_a_device_pixel_starts_on_the_next()
    {
        using var page = new Page(
            """
            <div style='display:flex;gap:22px;padding-left:20px'>
            <div style='flex:none;box-sizing:border-box;width:112px;height:20px;border:3px solid'></div>
            <div style='flex:none;width:100px;height:20px;background:rgb(255,0,0)'></div></div>
            """
        );
        page.Web.SetViewport(400, 300, deviceScale: 1.25);
        page.Web.Update();

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { DeviceScale = 1.25f });

        Near(193, 1.25f * Assert.Single(context.Rects, r => r.Color == Red).X);
    }

    // What would round away covers one device pixel, as in Chrome, unless it is hardly there.
    [Theory]
    [InlineData(1, "0.3px", 1)]
    [InlineData(1.5f, "0.2px", 1)]
    [InlineData(1, "0.05px", 0)]
    public void A_hairline_covers_a_device_pixel(float scale, string height, float pixels)
    {
        using var page = new Page($"<div style='width:100px;height:{height};background:rgb(255,0,0)'></div>");
        page.Web.SetViewport(400, 300, deviceScale: scale);
        page.Web.Update();

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { DeviceScale = scale });

        Near(pixels, scale * context.Rects.Where(r => r.Color == Red).Sum(r => r.H));
    }

    // The top and left sides of an outset border and the other two, as Chromium 159 shades them.
    [Theory]
    [InlineData("rgb(0,0,0)", 0xA8A8A8, 0x545454)]
    [InlineData("rgb(32,32,32)", 0xC8C8C8, 0x747474)]
    [InlineData("rgb(51,51,51)", 0x878787, 0x000000)]
    [InlineData("rgb(80,80,80)", 0xA4A4A4, 0x000000)]
    [InlineData("rgb(0,0,128)", 0x0000D4, 0x00002C)]
    [InlineData("rgb(255,0,0)", 0xFF0000, 0xAB0000)]
    [InlineData("rgb(148,163,184)", 0xCDE2FF, 0x505864)]
    [InlineData("rgb(235,235,235)", 0xFFFFFF, 0x979797)]
    [InlineData("rgb(238,238,238)", 0xEEEEEE, 0x9A9A9A)]
    public void A_bevels_shades_stand_out_from_each_other(string color, int light, int dark)
    {
        using var page = new Page($"<div style='width:40px;height:40px;border:4px outset {color}'></div>");

        RecordingDrawingContext context = page.Paint();

        Color[] shades = [Rgb(dark), Rgb(light)];
        Assert.Equal(shades, context.Rects.Where(r => r.Op == "FillPath").Select(r => r.Color));

        static Color Rgb(int value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    // Dash and gap in line widths, as Chrome fits them into a side of 150 px and one of 60 px.
    [Theory]
    [InlineData("1px dashed", 3, 2.069f, 3, 2.182f)]
    [InlineData("2px dashed", 3, 2.143f, 3, 2.4f)]
    [InlineData("4px dashed", 2, 0.958f, 2, 1.25f)]
    [InlineData("5px dotted", 0, 1.931f, 0, 1.831f)]
    public void Dashes_and_round_dots_fill_each_side_from_corner_to_corner(
        string border,
        float acrossDash,
        float acrossGap,
        float downDash,
        float downGap
    )
    {
        using var page = new Page(
            $"<div id=a style='box-sizing:border-box;width:150px;height:60px;border:{border} rgb(0,0,255)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Color == Blue)];
        Assert.Equal(["StrokePath", "StrokePath", "StrokePath", "StrokePath"], lines.Select(line => line.Op));
        float width = border[0] - '0';
        // A round dot reaches half its width past the line's end.
        float inset = border.EndsWith("dotted", StringComparison.Ordinal) ? width / 2 : 0;
        NearRect(new DisplayRect(inset, width / 2, 150 - 2 * inset, 0), lines[0]);
        NearRect(new DisplayRect(150 - width / 2, inset, 0, 60 - 2 * inset), lines[1]);
        NearRect(new DisplayRect(inset, 60 - width / 2, 150 - 2 * inset, 0), lines[2]);
        NearRect(new DisplayRect(width / 2, inset, 0, 60 - 2 * inset), lines[3]);
        for (int side = 0; side < 4; side++)
        {
            (float dash, float gap, _) = context.Dashes[side].Describe();
            Near(side % 2 == 0 ? acrossDash : downDash, dash);
            Near(side % 2 == 0 ? acrossGap : downGap, gap);
        }
    }

    // Three dashes would leave gaps of 8 px and four leave 2 px, both as far from the 5 px wanted.
    [Theory]
    [InlineData("width:46px;border-top:5px dashed", 0.4f)]
    [InlineData("width:86px;border-top:7px dashed", 0.571f)]
    public void Of_two_gaps_as_near_a_dashed_line_takes_the_narrow_one(string style, float gap)
    {
        using var page = new Page($"<div style='height:10px;{style} rgb(0,0,255)'></div>");

        Near(gap, Assert.Single(page.Paint().Dashes).Describe().Gap);
    }

    [Fact]
    public void A_thin_dotted_side_fills_its_ends_and_centres_the_square_dots_between_them()
    {
        using var page = new Page(
            "<div style='box-sizing:border-box;width:150px;height:60px;border-left:2px dotted rgb(0,0,255)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Color == Blue)];
        Assert.Equal([(0f, 2f), (3f, 54f), (58f, 2f)], lines.Select(line => (line.Y, line.H)));
        Assert.Equal((1f, 1f, 0f), context.Dashes[1].Describe());
    }

    // The first dot, the row of those between and the last one, as Chrome 150 places them.
    [Theory]
    [InlineData(1.25, 20, 1, new[] { 0f, 1, 2, 21, 24, 1 })]
    [InlineData(1, 4, 1, new[] { 0f, 1, 1, 1, 3, 1 })]
    [InlineData(1, 15, 2, new[] { 0f, 2, 5, 6, 13, 2 })]
    [InlineData(1, 14, 3, new[] { 0f, 3, 5, 3, 11, 3 })]
    [InlineData(1, 16, 3, new[] { 0f, 3, 7, 3, 13, 3 })]
    [InlineData(1, 18, 3, new[] { 0f, 4, 7, 3, 14, 4 })]
    public void The_square_dots_of_a_side_are_whole_device_pixels(double deviceScale, int length, int width, float[] dots)
    {
        RecordingDrawingContext context = PaintAt(
            deviceScale,
            $"<div style='width:{length}px;height:10px;border-top:{width}px dotted rgb(0,0,255)'></div>"
        );

        NearSpans(dots, deviceScale, context.Rects.Where(r => r.Color == Blue).Select(line => (line.X, line.W)));
    }

    // The short sides are as long as two dots, which touch: Chrome 150 draws one line with round ends.
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    public void Round_dots_with_no_gap_between_them_are_one_line(double deviceScale)
    {
        RecordingDrawingContext context = PaintAt(deviceScale, "<hr style='margin:0;border:5px dotted rgb(0,0,255)'>");

        Assert.Equal([false, true, false, true], context.Dashes.Select(dash => dash == DashStyle.Solid));
    }

    [Theory]
    [InlineData("2px dashed", 12, 1, 3, 2.04f)]
    [InlineData("4px dashed", 20, 2, 2, 1.009f)]
    [InlineData("4px dotted", 12, 2, 0, 2.012f)]
    // Chrome 159 sets these 39 dots 2 px in, and the box's edge cuts them.
    [InlineData("5px dotted", 12, 2, 0, 1.982f)]
    public void A_dashed_border_with_round_corners_is_one_line_around_the_box(
        string border,
        float radius,
        float inset,
        float dash,
        float gap
    )
    {
        using var page = new Page(
            $"<div style='box-sizing:border-box;width:150px;height:60px;border:{border} rgb(0,0,255);border-radius:{radius}px'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect line = Assert.Single(context.Rects, r => r.Color == Blue);
        NearRect(new DisplayRect(inset, inset, 150 - 2 * inset, 60 - 2 * inset), line);
        // The first dash starts where the top left corner ends.
        Assert.Equal((radius, inset), context.PathPoints[0][0]);
        if (border.StartsWith('5'))
            NearRect(new DisplayRect(0, 0, 150, 60), Assert.Single(context.RoundedClips));
        else
            Assert.Empty(context.RoundedClips);
        (float drawn, float between, _) = Assert.Single(context.Dashes).Describe();
        Near(dash, drawn);
        Near(gap, between);
    }

    // Chromium 159 bends a line only where its corner is round inside the border too. The dashes of this one fill all four
    // corners, 10 px long and 5 px apart at the top and 6.67 px at the sides, and the box's round edge cuts them.
    [Fact]
    public void A_dashed_border_as_wide_as_its_corners_are_round_has_four_straight_sides()
    {
        const string box = "box-sizing:border-box;width:100px;height:60px;border:5px dashed rgb(0,0,255)";
        using var page = new Page($"<div style='{box};border-radius:5px'></div>");
        using var rounder = new Page($"<div style='{box};border-radius:6px'></div>");

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Color == Blue)];
        Assert.Equal(4, lines.Length);
        NearRect(new DisplayRect(0, 2.5f, 100, 0), lines[0]);
        NearRect(new DisplayRect(97.5f, 0, 0, 60), lines[1]);
        NearRect(new DisplayRect(0, 57.5f, 100, 0), lines[2]);
        NearRect(new DisplayRect(2.5f, 0, 0, 60), lines[3]);
        Assert.Equal(
            [(2f, 1f), (2f, 1.33f), (2f, 1f), (2f, 1.33f)],
            context.Dashes.Select(dash => (dash.Describe().Dash, MathF.Round(dash.Describe().Gap, 2)))
        );
        Assert.Equal(4, context.RoundedClips.Count);
        Assert.All(context.RoundedClips, clip => NearRect(new DisplayRect(0, 0, 100, 60), clip));
        Assert.Equal(0, context.ClipDepth);
        Assert.Single(rounder.Paint().Rects, r => r.Color == Blue);
    }

    // Chromium 159's picture of it: the top and left sides follow the corner, and the dots of the others lie on straight lines
    // from corner to corner, 9.16 px apart at the right and 9.49 px at the bottom.
    [Fact]
    public void The_sides_of_a_dotted_border_away_from_its_one_round_corner_are_straight()
    {
        using var page = new Page(
            "<div style='box-sizing:border-box;width:100px;height:60px;border:5px dotted rgb(0,0,255);border-radius:20px 0 0 0'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Color == Blue)];
        Assert.Equal(4, lines.Length);
        NearRect(new DisplayRect(2, 2, 96, 56), lines[0]);
        NearRect(new DisplayRect(97.5f, 2.5f, 0, 55), lines[1]);
        NearRect(new DisplayRect(2.5f, 57.5f, 95, 0), lines[2]);
        NearRect(new DisplayRect(2, 2, 96, 56), lines[3]);
        Assert.Equal([1.831f, 1.898f], context.Dashes.Skip(1).Take(2).Select(dash => MathF.Round(dash.Describe().Gap, 3)));
    }

    [Fact]
    public void Clip_groups_clip_the_items_inside_them_and_end_at_their_pop()
    {
        var square = new DisplayRect(10, 10, 100, 50);
        var circle = new CornerRadius(6, 6);
        var ellipse = new CornerRadius(12, 4);
        RecordingDrawingContext context = PaintItems(
            null,
            new PushClipItem(null, square, default),
            new FillItem(null, new DisplayRect(0, 0, 400, 300), default, Rgb(255, 0, 0)),
            PopItem.Instance,
            new PushClipItem(null, square, new BoxRadii(circle, circle, circle, circle)),
            PopItem.Instance,
            new PushClipItem(null, square, new BoxRadii(ellipse, ellipse, ellipse, ellipse)),
            PopItem.Instance,
            new FillItem(null, new DisplayRect(0, 0, 5, 5), default, Rgb(0, 0, 255))
        );

        RecordingDrawingContext.RecordedClip clip = Assert.Single(context.ClipsF);
        Assert.Equal((10f, 10f, 100f, 50f, false), (clip.X, clip.Y, clip.W, clip.H, clip.Aliased));
        Assert.Equal((10f, 10f, 100f, 50f), context.Rects.Single(r => r.Color == Red).ActiveClip);
        Assert.Equal(6f, Assert.Single(context.RoundedClips).Radius);
        NearRect(square, Assert.Single(context.PathClips));
        Assert.Null(context.Rects.Single(r => r.Color == Blue).ActiveClip);
        Assert.Equal(0, context.ClipDepth);
    }

    [Fact]
    public void A_polygon_clips_along_its_outline()
    {
        Darkraise.Css.Values.CssNumeric[] at =
        [
            .. new[] { 0d, 0, 100, 0, 0, 50 }.Select(v => Darkraise.Css.Values.CssNumeric.Px(v)),
        ];
        var corners = at.Chunk(2)
            .Select(pair => new Darkraise.Css.Values.CssValueList(pair, Darkraise.Css.Values.CssSeparator.Space));
        var polygon = new Darkraise.Css.Values.CssFunctionValue("polygon", [.. corners]);
        RecordingDrawingContext context = PaintItems(
            null,
            new PushClipItem(null, DisplayShape.Of(polygon, default, new DisplayRect(10, 10, 100, 50))),
            new FillItem(null, new DisplayRect(0, 0, 400, 300), default, Rgb(255, 0, 0)),
            PopItem.Instance
        );
        Assert.Equal([(10f, 10f), (110f, 10f), (10f, 60f)], Assert.Single(context.ClipPathPoints));
        Assert.Equal(0, context.ClipDepth);
    }

    // Direct2D widens a rectangular clip to the box around it once its sides leave the axes.
    [Theory]
    [InlineData(10, false)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    public void A_square_clip_is_a_path_inside_a_group_turned_off_the_axes(float degrees, bool isRectangle)
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new PushTransformItem(null, Matrix3x2.CreateRotation(degrees * MathF.PI / 180, new Vector2(100, 100))),
            new PushClipItem(null, new DisplayRect(80, 80, 40, 20), default),
            PopItem.Instance,
            PopItem.Instance,
            new PushClipItem(null, new DisplayRect(80, 80, 40, 20), default),
            PopItem.Instance
        );

        Assert.Equal(isRectangle ? 2 : 1, context.ClipsF.Count);
        Assert.Equal(isRectangle ? 0 : 1, context.PathClips.Count);
    }

    [Fact]
    public void An_opacity_group_pushes_a_layer_around_its_items()
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new PushOpacityItem(null, 0.5f),
            new FillItem(null, new DisplayRect(0, 0, 5, 5), default, Rgb(255, 0, 0)),
            PopItem.Instance
        );

        Assert.Equal([0.5f], context.OpacityPushes);
        Assert.Single(context.Rects, r => r.Color == Red);
    }

    [Fact]
    public void A_transform_maps_its_items_after_the_zoom_and_ends_at_its_pop()
    {
        Matrix3x2 turn = Matrix3x2.CreateRotation(MathF.PI / 2) * Matrix3x2.CreateTranslation(100, 0);
        RecordingDrawingContext context = PaintItems(
            new WebPaintOptions { Zoom = 2 },
            new PushTransformItem(null, turn),
            new FillItem(null, new DisplayRect(0, 0, 10, 20), default, Rgb(255, 0, 0)),
            PopItem.Instance,
            new FillItem(null, new DisplayRect(0, 0, 1, 1), default, Rgb(0, 0, 255))
        );

        NearRect(new DisplayRect(160, 0, 40, 20), context.Rects.Single(r => r.Color == Red));
        NearRect(new DisplayRect(0, 0, 2, 2), context.Rects.Single(r => r.Color == Blue));
    }

    // Chrome 159 moves no box of such a group to a whole device pixel, at 1.25 and at 1.5.
    [Fact]
    public void A_box_in_a_moved_group_is_on_whole_pixels_of_the_page_and_moved_by_the_fraction()
    {
        RecordingDrawingContext context = PaintItems(
            new WebPaintOptions { Zoom = 1.25f },
            new PushTransformItem(null, Matrix3x2.CreateTranslation(3, -2)),
            new FillItem(null, new DisplayRect(10.4f, 10.4f, 23, 23), default, Rgb(255, 0, 0)),
            PopItem.Instance
        );

        NearRect(new DisplayRect(16.75f, 10.5f, 29, 29), Assert.Single(context.Rects, r => r.Color == Red));
    }

    // Where each matrix takes a box of 40 by 20 at (100, 100) on a page of 400 by 300: moved, flipped, turned, magnified,
    // flattened, and to no place at all.
    [Theory]
    [InlineData(1, 0, 0, 1, 299, 0, true)]
    [InlineData(1, 0, 0, 1, 400, 0, false)]
    [InlineData(1, 0, 0, 1, 0, -119, true)]
    [InlineData(1, 0, 0, 1, 0, -200, false)]
    [InlineData(-1, 0, 0, 1, 139, 0, true)]
    [InlineData(-1, 0, 0, 1, 0, 0, false)]
    [InlineData(-1, 0, 0, -1, 139, 119, true)]
    [InlineData(0, 1, -1, 0, 119, 0, true)]
    [InlineData(0, 1, -1, 0, 0, 0, false)]
    [InlineData(20, 0, 0, 20, -2000, -2000, true)]
    [InlineData(20, 0, 0, 20, 0, 0, false)]
    [InlineData(1, 0, 0, 0, 0, 150, false)]
    [InlineData(0, 0, 0, 0, 200, 150, false)]
    [InlineData(float.PositiveInfinity, 0, 0, 1, 0, 0, true)]
    [InlineData(float.NaN, 0, 0, 1, 0, 0, true)]
    public void A_transformed_box_and_its_shadow_are_drawn_only_where_they_can_show(
        float m11,
        float m12,
        float m21,
        float m22,
        float x,
        float y,
        bool isDrawn
    )
    {
        var box = new DisplayRect(100, 100, 40, 20);

        RecordingDrawingContext context = PaintItems(
            null,
            new PushTransformItem(null, new Matrix3x2(m11, m12, m21, m22, x, y)),
            new BoxShadowItem(null, box, default, 0, 4, 12, 0, Rgb(0, 0, 0), false),
            new FillItem(null, box, default, Rgb(255, 0, 0)),
            PopItem.Instance
        );

        Assert.Equal((isDrawn, isDrawn), (context.Images.Count > 0, context.Rects.Any(r => r.Color == Red)));
    }

    [Fact]
    public void The_clip_around_a_transform_bounds_what_shows_in_it_and_after_it()
    {
        var box = new DisplayRect(0, 0, 20, 20);
        DisplayColor hidden = Rgb(0, 255, 0);

        RecordingDrawingContext context = PaintItems(
            null,
            new PushClipItem(null, new DisplayRect(100, 100, 100, 100), default),
            new PushTransformItem(null, Matrix3x2.CreateTranslation(110, 110)),
            new PushClipItem(null, new DisplayRect(0, 0, 10, 10), default),
            new FillItem(null, box, default, Rgb(255, 0, 0)),
            new FillItem(null, box with { X = 200 }, default, hidden),
            PopItem.Instance,
            PopItem.Instance,
            new FillItem(null, box, default, hidden),
            new FillItem(null, box with { X = 150, Y = 150 }, default, Rgb(0, 0, 255)),
            PopItem.Instance,
            new FillItem(null, box, default, Rgb(255, 0, 0))
        );

        Assert.Equal([Red, Blue, Red], context.Rects.Select(r => r.Color));
    }

    // The second line of the double one, and the lower part of the thumb of a slider lower than it.
    [Fact]
    public void What_reaches_onto_the_page_from_bounds_outside_it_is_drawn()
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new DecorationItem(null, new DisplayRect(10, -25, 100, 10), DecorationLineStyle.Double, Rgb(0, 0, 255)),
            new FormFieldItem(null, FormFieldKind.Range, new DisplayRect(10, -6, 100, 4), default) { Value = 0.5f }
        );

        Assert.Equal([-25f, -5f], context.Rects.Where(r => r.Color == Blue).Select(r => r.Y));
        Near(4, Assert.Single(context.Rects, r => r.Op == "FillEllipse").Bottom());
    }

    [Fact]
    public void A_shadow_on_the_page_shows_of_a_line_outside_it()
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new DecorationItem(null, new DisplayRect(10, -20, 100, 2), DecorationLineStyle.Solid, Rgb(0, 0, 255))
            {
                Shadows = [new TextShadow(0, 30, 0, Rgb(255, 0, 0))],
            }
        );

        NearRect(new DisplayRect(10, 10, 100, 2), Assert.Single(context.Rects, r => r.Color == Red));
    }

    [Fact]
    public void Multiplying_a_transform_maps_points_through_it_before_the_current_one()
    {
        IDrawingContext context = new RecordingDrawingContext();
        context.Translate(5, 5);
        context.Scale(2, 2);

        context.MultiplyTransform(Matrix3x2.CreateRotation(MathF.PI / 2) * Matrix3x2.CreateTranslation(3, 0));

        (float x, float y) = context.TransformPoint(1, 0);
        Near(16, x);
        Near(12, y);
    }

    [Fact]
    public void Markers_and_decorations_draw_their_shapes_in_their_bounds()
    {
        var square = new DisplayRect(10, 10, 8, 8);
        RecordingDrawingContext context = PaintItems(
            null,
            new MarkerItem(null, square, MarkerShape.Disc, Rgb(255, 0, 0)),
            new MarkerItem(null, square with { X = 30 }, MarkerShape.Square, Rgb(255, 0, 0)),
            new MarkerItem(null, square with { X = 50 }, MarkerShape.DisclosureClosed, Rgb(255, 0, 0)),
            new DecorationItem(null, new DisplayRect(10, 40, 100, 2), DecorationLineStyle.Solid, Rgb(0, 0, 255)),
            new DecorationItem(null, new DisplayRect(10, 60, 100, 2), DecorationLineStyle.Double, Rgb(0, 0, 255)),
            new DecorationItem(null, new DisplayRect(10, 80, 100, 2), DecorationLineStyle.Wavy, Rgb(0, 0, 255))
        );

        Assert.Equal(["FillEllipse", "FillRectangle", "FillPath"], context.Rects.Where(r => r.Color == Red).Select(r => r.Op));
        RecordingDrawingContext.RecordedRect triangle = context.Rects.Single(r => r.Op == "FillPath");
        Near(50, triangle.X);
        Near(0.86f * 8, triangle.W);
        Near(8, triangle.H);
        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Color == Blue)];
        Assert.Equal(["FillRectangle", "FillRectangle", "FillRectangle", "StrokePath"], lines.Select(r => r.Op));
        NearRect(new DisplayRect(10, 40, 100, 2), lines[0]);
        Assert.Equal(60f, lines[1].Y);
        Assert.Equal(64f, lines[2].Y);
    }

    [Theory]
    [InlineData(MarkerShape.DisclosureClosed, 50)]
    [InlineData(MarkerShape.DisclosureClosedLeft, 50 + 0.14f * 8)]
    public void A_closed_triangle_stands_on_the_side_its_list_begins(MarkerShape shape, float left)
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new MarkerItem(null, new DisplayRect(50, 10, 8, 8), shape, Rgb(255, 0, 0))
        );

        RecordingDrawingContext.RecordedRect triangle = Assert.Single(context.Rects, r => r.Op == "FillPath");
        Near(left, triangle.X);
        Near(0.86f * 8, triangle.W);
    }

    [Fact]
    public void The_shadows_of_a_line_are_drawn_before_it_the_last_one_first()
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new DecorationItem(null, new DisplayRect(10, 40, 100, 2), DecorationLineStyle.Solid, Rgb(0, 255, 0))
            {
                Shadows = [new TextShadow(2, 3, 0, Rgb(255, 0, 0)), new TextShadow(-1, 0, 0, Rgb(0, 0, 255)), default],
            }
        );

        Assert.Equal([Blue, Red, new Color(0, 255, 0)], context.Rects.Select(r => r.Color));
        NearRect(new DisplayRect(9, 40, 100, 2), context.Rects[0]);
        NearRect(new DisplayRect(12, 43, 100, 2), context.Rects[1]);
        NearRect(new DisplayRect(10, 40, 100, 2), context.Rects[2]);
    }

    // A blur of 8 px is a Gaussian with a deviation of 4.
    [Fact]
    public void A_lines_blurred_shadow_is_made_of_faint_lines_around_its_place()
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new DecorationItem(null, new DisplayRect(10, 40, 100, 2), DecorationLineStyle.Solid, Rgb(0, 0, 255))
            {
                Shadows = [new TextShadow(20, 30, 8, Rgb(255, 0, 0))],
            }
        );

        RecordingDrawingContext.RecordedRect[] copies = [.. context.Rects.SkipLast(1)];
        Assert.Equal(Blue, context.Rects[^1].Color);
        Assert.All(copies, copy => Assert.Equal(new Color(255, 0, 0, copy.Color.A), copy.Color));
        Assert.All(copies, copy => Assert.InRange(copy.Color.A, 1, 60));
        Assert.Equal(30f, copies.Average(copy => copy.X), 0.8f);
        Assert.Equal(70f, copies.Average(copy => copy.Y), 0.8f);
        Assert.Equal(4, Math.Sqrt(copies.Average(copy => Math.Pow(copy.Y - 70, 2))), 0.6);
    }

    [Fact]
    public void The_page_scrollbar_shows_only_when_visible_and_keeps_its_screen_size_at_every_zoom()
    {
        using var page = new Page("<div style='height:3000px'></div>");
        var bars = new WebScrollbars();

        Assert.DoesNotContain(page.Paint(new WebPaintOptions { Scrollbars = bars }).Rects, r => r.Op == "FillRoundedRect");
        bars.ForceVisible = true;
        RecordingDrawingContext light = page.Paint(new WebPaintOptions { Scrollbars = bars, Zoom = 2 });
        using var darkPage = new Page("<style>:root { color-scheme: dark }</style><div style='height:3000px'></div>");
        darkPage.Web.ScrollBy(0, 1350);
        darkPage.Web.Update();
        RecordingDrawingContext dark = darkPage.Paint(new WebPaintOptions { Scrollbars = bars });

        RecordingDrawingContext.RecordedRect top = Assert.Single(light.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(new Color(0, 0, 0, 115), top.Color);
        NearRect(new DisplayRect(800 - 2 - 6, 2, 6, 600 * 596 / 6000f), top);
        RecordingDrawingContext.RecordedRect middle = Assert.Single(dark.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(new Color(255, 255, 255, 115), middle.Color);
        float length = Math.Max(24, 296 * 300 / 3000f);
        NearRect(new DisplayRect(400 - 2 - 6, 2 + (296 - length) * 0.5f, 6, length), middle);
    }

    [Fact]
    public void A_scroll_container_draws_its_bar_inside_its_scrollport()
    {
        using var page = new Page(
            "<div id=a style='margin:20px;width:200px;height:100px;overflow:auto'><div style='height:400px'></div></div>"
        );

        RecordingDrawingContext context = page.Paint(
            new WebPaintOptions { Scrollbars = new WebScrollbars { ForceVisible = true } }
        );

        PushScrollItem scroll = page.Item<PushScrollItem>("a");
        RecordingDrawingContext.RecordedRect thumb = Assert.Single(context.Rects, r => r.Op == "FillRoundedRect");
        NearRect(new DisplayRect(scroll.Viewport.Right - 8, scroll.Viewport.Y + 2, 6, 96 * 100 / 400f), thumb);
    }

    [Fact]
    public void A_bar_shows_while_scrolling_and_for_a_second_after_and_while_the_pointer_is_over_it()
    {
        var bars = new WebScrollbars();
        bars.Scrolled(null, TimeSpan.FromSeconds(10));

        Assert.True(bars.IsVisible(null, TimeSpan.FromSeconds(10.9)));
        Assert.Equal(TimeSpan.FromSeconds(11), bars.NextChangeAt(TimeSpan.FromSeconds(10.5)));
        Assert.False(bars.IsVisible(null, TimeSpan.FromSeconds(11)));
        Assert.Null(bars.NextChangeAt(TimeSpan.FromSeconds(11)));
        bars.PointerOver(null, page: true);
        Assert.True(bars.IsVisible(null, TimeSpan.FromSeconds(20)));
        bars.PointerOver(null, page: false);
        Assert.False(bars.IsVisible(null, TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void Runs_outside_the_viewport_are_not_shaped_and_a_run_is_shaped_once_while_it_is_painted()
    {
        using var page = new Page("<p style='margin:0'>Top</p><p style='margin:2000px 0 0'>Below</p>");

        RecordingDrawingContext first = page.Paint();
        RecordingDrawingContext second = page.Paint();

        Assert.Equal(["Top"], first.Shapes.Select(s => s.Text));
        Assert.Empty(second.Shapes);
        Assert.Equal(["Top"], second.ShapedDraws.Select(d => d.Text));
        Assert.Equal(1, page.Painter.CachedRunCount);
    }

    [Fact]
    public void A_painted_page_leaves_the_context_as_it_found_it()
    {
        using var page = new Page(
            "<div style='overflow:hidden;border-radius:6px;opacity:0.5;transform:rotate(10deg)'>"
                + "<div style='overflow:auto;height:50px'><p style='height:200px'>Text</p></div></div>"
        );
        var context = new RecordingDrawingContext();
        ((IDrawingContext)context).Translate(7, 9);

        page.Painter.Paint(context, page.List, page.Web.Images, new WebPaintOptions { Zoom = 1.5f });

        Assert.Equal(0, context.ClipDepth);
        Assert.Equal((7f, 9f), context.TransformPoint(0, 0));
        Assert.Equal((8f, 9f), context.TransformPoint(1, 0));
    }
}
