using System.Numerics;
using Darkraise.Css;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Tests;

public sealed class WebViewPainterTests
{
    private const string Sheet = "<style>* { font-family: WebBox; } body { margin: 0; }</style>";

    private const string RedPixels =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAEUlEQVR4nGP4z8DwH4QZYAwAR8oH+WdZbrcAAAAASUVORK5CYII=";

    private static readonly Color Blue = new(0, 0, 255);
    private static readonly Color Red = new(255, 0, 0);
    private static readonly Color ChromeAccent = new(0, 117, 255);

    private static readonly Lazy<FontFace> BoxFont = new(() =>
        FontFile.Load(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0]
    );

    // A page loaded through a manual host and painted once, with the measurer the painter draws through.
    private sealed class Page : IDisposable
    {
        internal Page(string html, float width = 400, float height = 300)
        {
            Measurer = WebTextMeasurers.Wrap(new FontFileTextMeasurer(BoxFont.Value));
            Web = WebPage.Create(
                new WebPageOptions
                {
                    TextMeasurer = Measurer,
                    Media = new CssMedia { ViewportWidth = width, ViewportHeight = height },
                },
                Host
            );
            Task<WebLoadResult> load = Web.LoadHtml(Sheet + html, AppContext.BaseDirectory);
            Host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            Assert.NotNull(Web.Update());
            Painter = new DisplayListPainter(Measurer);
        }

        internal ManualWebHost Host { get; } = new();

        internal WebPage Web { get; }

        internal IWebTextMeasurer Measurer { get; }

        internal DisplayListPainter Painter { get; }

        internal DisplayList List => Web.Frame!;

        // Runs background work (decodes) and paints the next frame of the page.
        internal void Settle()
        {
            Host.RunUntilIdle();
            Web.Update();
        }

        internal RecordingDrawingContext Paint(WebPaintOptions? options = null)
        {
            var context = new RecordingDrawingContext();
            Painter.Paint(context, List, Web.Images, options ?? new WebPaintOptions());
            return context;
        }

        internal T Item<T>(string id)
            where T : DisplayItem => List.Items.OfType<T>().First(item => item.Element?.Id == id);

        public void Dispose()
        {
            Painter.Dispose();
            Web.Dispose();
        }
    }

    private static IWebTextMeasurer Measurer() => WebTextMeasurers.Wrap(new FontFileTextMeasurer(BoxFont.Value));

    // Paints items built by hand, for cases a page does not reach easily.
    private static RecordingDrawingContext PaintItems(WebPaintOptions? options, params DisplayItem[] items)
    {
        var context = new RecordingDrawingContext();
        using var painter = new DisplayListPainter(Measurer());
        painter.Paint(context, new DisplayList(items, [], 400, 300), null, options ?? new WebPaintOptions());
        return context;
    }

    private static DisplayColor Css(byte r, byte g, byte b, float a = 1) => new(r / 255f, g / 255f, b / 255f, a);

    private static void Near(float expected, float actual) => Assert.InRange(actual, expected - 0.01f, expected + 0.01f);

    private static void NearRect(DisplayRect expected, RecordingDrawingContext.RecordedRect actual)
    {
        Near(expected.X, actual.X);
        Near(expected.Y, actual.Y);
        Near(expected.Width, actual.W);
        Near(expected.Height, actual.H);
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

    [Fact]
    public void Sides_of_different_colours_fill_one_trapezoid_each_in_side_order()
    {
        using var page = new Page(
            "<div id=a style='width:100px;height:40px;border:4px solid;"
                + "border-color:rgb(255,0,0) rgb(0,255,0) rgb(0,0,255) rgb(255,255,0)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        DisplayRect box = page.Item<BorderItem>("a").Bounds;
        RecordingDrawingContext.RecordedRect[] sides = [.. context.Rects.Where(r => r.Op == "FillPath")];
        Assert.Equal([Red, new Color(0, 255, 0), Blue, new Color(255, 255, 0)], sides.Select(s => s.Color));
        NearRect(new DisplayRect(box.X, box.Y, box.Width, 4), sides[0]);
        NearRect(new DisplayRect(box.Right - 4, box.Y, 4, box.Height), sides[1]);
    }

    [Fact]
    public void A_dashed_border_strokes_each_side_along_its_middle_with_dashes_three_widths_long()
    {
        using var page = new Page("<div id=a style='width:100px;height:40px;border:2px dashed rgb(0,0,255)'></div>");

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedRect[] lines = [.. context.Rects.Where(r => r.Op == "DrawLine" && r.Color == Blue)];
        Assert.Equal(4, lines.Length);
        Assert.All(lines, line => Assert.Equal(2f, line.Thickness));
        DisplayRect box = page.Item<BorderItem>("a").Bounds;
        Near(box.Y + 1, lines[0].Y);
        Assert.All(context.Dashes, dash => Assert.Equal((3f, 3f, 0f), dash.Describe()));
    }

    [Fact]
    public void A_run_is_shaped_in_its_measured_font_with_the_layout_advances_and_drawn_on_its_baseline()
    {
        using var page = new Page("<p id=a style='margin:0;font-size:20px;font-weight:700;color:rgb(0,128,0)'>Hello world</p>");

        RecordingDrawingContext context = page.Paint();

        TextRunItem run = page.List.Items.OfType<TextRunItem>().Single();
        RecordingDrawingContext.RecordedShape shape = Assert.Single(context.Shapes);
        Assert.Equal(("Hello world", "WebBox", 20f, 700 << 16), (shape.Text, shape.FontFamily, shape.EmSize, shape.FontStyle));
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

        Assert.Equal([700 << 16, 400 << 16], context.Shapes.Select(shape => shape.FontStyle));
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

    [Fact]
    public void Clip_groups_clip_the_items_inside_them_and_end_at_their_pop()
    {
        var square = new DisplayRect(10, 10, 100, 50);
        var circle = new CornerRadius(6, 6);
        var ellipse = new CornerRadius(12, 4);
        RecordingDrawingContext context = PaintItems(
            null,
            new PushClipItem(null, square, default),
            new FillItem(null, new DisplayRect(0, 0, 400, 300), default, Css(255, 0, 0)),
            PopItem.Instance,
            new PushClipItem(null, square, new BoxRadii(circle, circle, circle, circle)),
            PopItem.Instance,
            new PushClipItem(null, square, new BoxRadii(ellipse, ellipse, ellipse, ellipse)),
            PopItem.Instance,
            new FillItem(null, new DisplayRect(0, 0, 5, 5), default, Css(0, 0, 255))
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
    public void An_opacity_group_pushes_a_layer_around_its_items()
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new PushOpacityItem(null, 0.5f),
            new FillItem(null, new DisplayRect(0, 0, 5, 5), default, Css(255, 0, 0)),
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
            new FillItem(null, new DisplayRect(0, 0, 10, 20), default, Css(255, 0, 0)),
            PopItem.Instance,
            new FillItem(null, new DisplayRect(0, 0, 1, 1), default, Css(0, 0, 255))
        );

        NearRect(new DisplayRect(160, 0, 40, 20), context.Rects.Single(r => r.Color == Red));
        NearRect(new DisplayRect(0, 0, 2, 2), context.Rects.Single(r => r.Color == Blue));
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
    public void An_image_draws_its_pixels_over_its_destination_clipped_to_its_content_box()
    {
        using var page = new Page(
            $"<img id=a src='{RedPixels}' style='display:block;width:40px;height:20px;object-fit:contain'>"
                + $"<img id=b src='{RedPixels}' style='display:block;width:8px;height:8px;image-rendering:pixelated'>"
        );

        Assert.Empty(page.Paint().Images);
        page.Settle();
        RecordingDrawingContext context = page.Paint();

        ImageItem a = page.Item<ImageItem>("a");
        RecordingDrawingContext.RecordedImage[] images = [.. context.Images];
        Assert.Equal(2, images.Length);
        Assert.Equal((2, 2, BitmapInterpolation.Linear), (images[0].PixelWidth, images[0].PixelHeight, images[0].Interpolation));
        Assert.Equal(
            (a.Destination.X, a.Destination.Y, a.Destination.Width),
            (images[0].DestX, images[0].DestY, images[0].DestW)
        );
        Assert.Equal((a.Clip.X, a.Clip.Y, a.Clip.Width, a.Clip.Height), images[0].ActiveClip);
        Assert.Equal(BitmapInterpolation.NearestNeighbor, images[1].Interpolation);
    }

    [Theory]
    [InlineData("border-radius:20px", 20, 40)]
    [InlineData("border-radius:20px;border:4px solid;padding:6px", 10, 40)]
    [InlineData("border-radius:50%;object-fit:cover", 20, 40)]
    public void An_images_corners_are_rounded_with_its_box(string style, float radius, float size)
    {
        using var page = new Page($"<img id=a src='{RedPixels}' style='display:block;width:40px;height:40px;{style}'>");
        page.Paint();
        page.Settle();
        RecordingDrawingContext context = page.Paint();

        Assert.Single(context.Images);
        RecordingDrawingContext.RecordedRect clip = Assert.Single(context.RoundedClips);
        Assert.Equal((size, size, radius), (clip.W, clip.H, clip.Radius));
    }

    [Fact]
    public void A_broken_image_draws_its_icon_with_its_alt_text_or_in_a_silver_frame_without_one()
    {
        using var page = new Page(
            "<img id=a src='missing.png' alt='Gone' width=120 height=40 style='display:block;color:rgb(0,0,255);font:10px/30px a'>"
                + "<img id=b src='missing.png' width=120 height=40 style='display:block'>"
        );
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        ImageItem a = page.Item<ImageItem>("a");
        Assert.Equal(WebImageState.Broken, page.Web.Images!.StateOf(a));
        RecordingDrawingContext.RecordedRect frame = Assert.Single(context.Rects, r => r.Color == new Color(192, 192, 192));
        Assert.Equal(("DrawRectangle", 1f), (frame.Op, frame.Thickness));
        NearRect(page.Item<ImageItem>("b").Clip, frame);
        var icon = new DisplayRect(a.Clip.X, a.Clip.Y, 16, 16);
        Assert.Contains(
            context.Rects,
            r => r.Color == Color.White && r.X >= icon.X && r.Right() <= icon.Right && r.Y >= icon.Y && r.Bottom() <= icon.Bottom
        );
        RecordingDrawingContext.RecordedGlyphs alt = Assert.Single(context.ShapedDraws);
        Assert.Equal(("Gone", Blue), (alt.Text, alt.Color));
        Near(a.Clip.X + 16, alt.X);
        Near(a.Clip.Y + 18, alt.Baseline);
    }

    [Fact]
    public void Gradients_draw_a_strip_along_a_linear_line_and_a_raster_of_a_radial_one_at_the_device_size()
    {
        using var page = new Page(
            "<div style='width:100px;height:50px;background:linear-gradient(to right, rgb(255,0,0), rgb(0,0,255))'></div>"
                + "<div style='width:100px;height:50px;background:radial-gradient(rgb(255,0,0), rgb(0,0,255))'></div>"
        );

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { Zoom = 2 });

        Assert.Equal([(200, 1), (200, 100)], context.Images.Select(i => (i.PixelWidth, i.PixelHeight)));
        Assert.Equal(BitmapInterpolation.Linear, context.Images[0].Interpolation);
    }

    [Fact]
    public void A_background_image_is_tiled_over_its_area_from_a_sheet_of_copies()
    {
        using var page = new Page(
            $"<div id=a style='width:300px;height:40px;background:url({RedPixels})'></div>"
                + $"<div id=b style='width:40px;height:20px;background:url({RedPixels}) 5px 6px no-repeat;border-radius:4px'></div>"
        );

        // Its header gives the tile's size and a new layout, whose paint has the pixels decoded.
        Assert.Empty(page.Paint().Images);
        page.Settle();
        Assert.Empty(page.Paint().Images);
        page.Settle();
        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedImage[] images = [.. context.Images];
        Assert.Equal(3, images.Length);
        // A 2x2 image is repeated 128 times each way into one 256x256 bitmap; 300 pixels take two of them.
        Assert.Equal(
            [(256, 256, 0f, 0f, 256f), (256, 256, 256f, 0f, 256f)],
            images[..2].Select(i => (i.PixelWidth, i.PixelHeight, i.DestX, i.DestY, i.DestW))
        );
        Assert.Equal((0f, 0f, 300f, 40f), images[0].ActiveClip);
        Assert.Equal(
            (2, 2, 5f, 46f, 2f),
            (images[2].PixelWidth, images[2].PixelHeight, images[2].DestX, images[2].DestY, images[2].DestW)
        );
    }

    [Fact]
    public void A_missing_background_image_draws_nothing()
    {
        using var page = new Page("<div style='width:40px;height:40px;background:url(missing.png)'></div>");
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        Assert.Empty(context.Images);
        Assert.Equal((400f, 300f), Assert.Single(context.Rects.Select(r => (r.W, r.H))));
    }

    // Direct2D's bitmaps end at 16,384 pixels on most hardware; a longer strip would not be drawn at all.
    [Fact]
    public void A_gradient_longer_than_a_bitmap_is_drawn_from_a_shorter_strip()
    {
        using var page = new Page("<div style='height:30000px;background:linear-gradient(rgb(255,0,0), rgb(0,0,255))'></div>");

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { Zoom = 2 });

        Assert.Equal((16384, 1), Assert.Single(context.Images.Select(i => (i.PixelWidth, i.PixelHeight))));
    }

    [Fact]
    public void A_small_repeating_gradient_over_a_huge_box_draws_only_the_tiles_on_screen()
    {
        using var page = new Page(
            "<div style='width:100000px;height:100000px;background:radial-gradient(rgb(255,0,0), rgb(0,0,255)) 2px 2px / 4px 4px'></div>"
        );

        RecordingDrawingContext context = page.Paint(new WebPaintOptions());

        // Columns at -2, 2, 6, ... 398 and rows at -2, 2, ... 298 reach the 400x300 view; the rest of the box is skipped.
        Assert.Equal(101 * 76, context.Images.Count);
    }

    [Fact]
    public void A_checked_checkbox_fills_the_browser_accent_with_a_white_mark_unless_accent_color_is_set()
    {
        var box = new DisplayRect(10, 10, 13, 13);
        RecordingDrawingContext context = PaintItems(
            null,
            new FormFieldItem(null, FormFieldKind.CheckBox, box, Css(0, 0, 0)) { IsChecked = true },
            new FormFieldItem(null, FormFieldKind.CheckBox, box with { X = 40 }, Css(255, 0, 0))
            {
                IsChecked = true,
                HasAccentColor = true,
            },
            new FormFieldItem(null, FormFieldKind.CheckBox, box with { X = 70 }, Css(0, 0, 0))
        );

        RecordingDrawingContext.RecordedRect accent = Assert.Single(context.Rects, r => r.Color == ChromeAccent);
        NearRect(box, accent);
        Assert.Contains(
            context.Rects,
            r => r.Op == "StrokePath" && r.Color == Color.White && r.X > box.X && r.Right() < box.Right
        );
        Assert.Contains(context.Rects, r => r.Color == Red && r.X == 40);
        Assert.Contains(context.Rects, r => r.Color == Color.White && r.X >= 70 && r.Op == "FillRoundedRect");
        Assert.Contains(context.Rects, r => r.Color == new Color(118, 118, 118) && r.X >= 70);
    }

    // The greys on both sides of where Chrome 150 changes the palette: the accent has less than 3:1 against the control.
    [Theory]
    [InlineData(FormFieldKind.Range, false, 138, false)]
    [InlineData(FormFieldKind.Range, false, 140, true)]
    [InlineData(FormFieldKind.Range, true, 132, false)]
    [InlineData(FormFieldKind.Range, true, 134, true)]
    [InlineData(FormFieldKind.Progress, false, 140, true)]
    [InlineData(FormFieldKind.Progress, true, 132, false)]
    [InlineData(FormFieldKind.CheckBox, false, 148, false)]
    [InlineData(FormFieldKind.CheckBox, false, 150, true)]
    [InlineData(FormFieldKind.CheckBox, true, 132, false)]
    [InlineData(FormFieldKind.Radio, false, 150, true)]
    [InlineData(FormFieldKind.Radio, true, 132, false)]
    [InlineData(FormFieldKind.Radio, true, 134, true)]
    public void A_control_whose_accent_would_hardly_show_takes_the_other_schemes_palette(
        FormFieldKind kind,
        bool darkScheme,
        byte grey,
        bool darkPalette
    )
    {
        FormFieldItem Field(bool isChecked, bool isDisabled) =>
            new(null, kind, new DisplayRect(10, 10, 60, 16), Css(grey, grey, grey))
            {
                IsChecked = isChecked,
                IsDisabled = isDisabled,
                HasAccentColor = true,
                UsesDarkScheme = darkScheme,
                Value = 0.5f,
            };
        var dark = new Color(59, 59, 59);
        bool isTrack = kind is FormFieldKind.Range or FormFieldKind.Progress;
        Color light = isTrack ? new Color(239, 239, 239) : Color.White;

        RecordingDrawingContext shown = PaintItems(null, Field(isChecked: true, isDisabled: false));
        Assert.Contains(shown.Rects, r => r.Color == (darkPalette ? dark : light));
        Assert.DoesNotContain(shown.Rects, r => r.Color == (darkPalette ? light : dark));

        // A box without its mark shows no accent, and a disabled control has none.
        if (!isTrack)
            Assert.Contains(
                PaintItems(null, Field(isChecked: false, isDisabled: false)).Rects,
                r => r.Color == (darkScheme ? dark : light)
            );
        Color own = darkScheme ? dark : light;
        Assert.DoesNotContain(
            PaintItems(null, Field(isChecked: true, isDisabled: true)).Rects,
            r => r.Color with { A = 255 } == (own == dark ? light : dark)
        );
    }

    // Chrome 150's colours, light and dark, and its bar: half the element's height with a pixel of border.
    [Theory]
    [InlineData("value=0.6", false, 16, 124, 16)]
    [InlineData("max=100 low=30 high=70 optimum=90 value=50", false, 255, 185, 0)]
    [InlineData("max=100 low=30 high=70 optimum=90 value=20", false, 216, 59, 1)]
    [InlineData("value=0.6", true, 116, 179, 116)]
    [InlineData("max=100 low=30 high=70 optimum=90 value=50", true, 242, 200, 18)]
    [InlineData("max=100 low=30 high=70 optimum=90 value=20", true, 233, 143, 109)]
    public void A_meters_colour_tells_how_far_its_value_is_from_the_optimum(string attributes, bool dark, int r, int g, int b)
    {
        using var page = new Page(
            $"<meter id=m {attributes} style='display:block;width:102px;height:16px;accent-color:red;color-scheme:{(dark ? "dark" : "light")}'></meter>"
        );

        RecordingDrawingContext context = page.Paint();

        FormFieldItem item = page.Item<FormFieldItem>("m");
        RecordingDrawingContext.RecordedRect fill = Assert.Single(
            context.Rects,
            rect => rect.Color == new Color((byte)r, (byte)g, (byte)b)
        );
        Assert.Equal((0f, 4f, 8f), (fill.X, fill.Y, fill.H));
        Near(1 + item.Value * 100, fill.W);
        Assert.DoesNotContain(context.Rects, rect => rect.Color == Red);
    }

    [Fact]
    public void A_progress_bar_fills_to_its_value()
    {
        using var page = new Page("<progress value=30 max=40 style='display:block;width:102px;height:16px'></progress>");

        RecordingDrawingContext context = page.Paint();

        Near(76, Assert.Single(context.Rects, rect => rect.Color == new Color(0, 117, 255)).W);
    }

    [Fact]
    public void A_select_insets_its_text_and_draws_its_arrow_in_the_text_colour_at_its_padding_edge()
    {
        using var page = new Page(
            "<select id=s style='position:absolute;left:0;top:0;width:100px;padding:0 8px;border:0;accent-color:rgb(255,0,0);color:rgb(0,0,255)'>"
                + "<option>ab</select>"
        );

        RecordingDrawingContext context = page.Paint();

        Near(12, Assert.Single(context.ShapedDraws).X);
        Near(100, page.Item<FormFieldItem>("s").Bounds.Right);
        Assert.Equal(Blue, Assert.Single(context.Rects, r => r.Op == "StrokePath").Color);
    }

    [Fact]
    public void A_text_areas_lines_show_through_its_padding()
    {
        using var page = new Page(
            "<textarea id=t style='position:absolute;left:0;top:0;width:100px;height:10px;padding:5px;border:0;font:10px/10px a'>a\nb\nc</textarea>"
        );

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(["a", "b"], context.ShapedDraws.Select(run => run.Text));
        Assert.Equal(20, page.Item<PushClipItem>("t").Bounds.Height);
    }

    [Fact]
    public void A_range_puts_its_thumb_at_its_value_and_a_select_draws_its_arrow_at_the_end()
    {
        var range = new DisplayRect(0, 0, 116, 16);
        var select = new DisplayRect(0, 40, 100, 20);
        RecordingDrawingContext context = PaintItems(
            null,
            new FormFieldItem(null, FormFieldKind.Range, range, Css(0, 0, 0)) { Value = 0.3f },
            new FormFieldItem(null, FormFieldKind.Select, select, Css(0, 0, 0))
        );

        RecordingDrawingContext.RecordedRect thumb = context.Rects.Last(r => r.Op == "FillEllipse");
        Near(16 / 2f + 0.3f * (116 - 16), thumb.X + thumb.W / 2);
        // The page follows the drag of the box the painter fills, in a lower control too.
        DisplayRect low = FormFieldItem.RangeThumb(range with { Y = 10, Height = 4 }, 0.3f);
        Assert.Equal((thumb.X, 4, 16, 16), (low.X, low.Y, low.Width, low.Height));
        RecordingDrawingContext.RecordedRect arrow = Assert.Single(context.Rects, r => r.Op == "StrokePath");
        Assert.InRange(arrow.X, select.Right - 16, select.Right);
        Assert.InRange(arrow.Y, select.Y, select.Bottom);
    }

    [Fact]
    public void Markers_and_decorations_draw_their_shapes_in_their_bounds()
    {
        var square = new DisplayRect(10, 10, 8, 8);
        RecordingDrawingContext context = PaintItems(
            null,
            new MarkerItem(null, square, MarkerShape.Disc, Css(255, 0, 0)),
            new MarkerItem(null, square with { X = 30 }, MarkerShape.Square, Css(255, 0, 0)),
            new MarkerItem(null, square with { X = 50 }, MarkerShape.DisclosureClosed, Css(255, 0, 0)),
            new DecorationItem(null, new DisplayRect(10, 40, 100, 2), DecorationLineStyle.Solid, Css(0, 0, 255)),
            new DecorationItem(null, new DisplayRect(10, 60, 100, 2), DecorationLineStyle.Double, Css(0, 0, 255)),
            new DecorationItem(null, new DisplayRect(10, 80, 100, 2), DecorationLineStyle.Wavy, Css(0, 0, 255))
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

    [Fact]
    public void Box_shadows_pass_their_offsets_blur_spread_colour_and_inset_to_the_context()
    {
        var radius = new CornerRadius(4, 4);
        RecordingDrawingContext context = PaintItems(
            null,
            new BoxShadowItem(
                null,
                new DisplayRect(10, 10, 50, 30),
                new BoxRadii(radius, radius, radius, radius),
                2,
                3,
                6,
                1,
                Css(0, 0, 0, 0.5f),
                false
            )
        );

        RecordingDrawingContext.RecordedShadow shadow = Assert.Single(context.Shadows);
        Assert.Equal((10f, 10f, 50f, 30f, 4f), (shadow.X, shadow.Y, shadow.W, shadow.H, shadow.Radius));
        Assert.Equal(new BoxShadow(2, 3, 6, 1, new Color(0, 0, 0, 128)), shadow.Shadow);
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

internal static class RecordedRectExtensions
{
    internal static float Right(this RecordingDrawingContext.RecordedRect rect) => rect.X + rect.W;

    internal static float Bottom(this RecordingDrawingContext.RecordedRect rect) => rect.Y + rect.H;
}
