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

public sealed class WebViewControlPainterTests
{
    [Fact]
    public void A_checked_checkbox_fills_the_browser_accent_with_a_white_mark_unless_accent_color_is_set()
    {
        var box = new DisplayRect(10, 10, 13, 13);
        RecordingDrawingContext context = PaintItems(
            null,
            new FormFieldItem(null, FormFieldKind.CheckBox, box, Rgb(0, 0, 0)) { IsChecked = true },
            new FormFieldItem(null, FormFieldKind.CheckBox, box with { X = 40 }, Rgb(255, 0, 0))
            {
                IsChecked = true,
                HasAccentColor = true,
            },
            new FormFieldItem(null, FormFieldKind.CheckBox, box with { X = 70 }, Rgb(0, 0, 0))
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

    // Chrome 150's colours of each state, in the order it draws them: ground, border or accent, mark or thumb.
    [Theory]
    [InlineData(FormFieldKind.CheckBox, "", "255,255,255,255 118,118,118,255")]
    [InlineData(FormFieldKind.CheckBox, "off", "245,245,245,173 118,118,118,77")]
    [InlineData(FormFieldKind.CheckBox, "dark", "59,59,59,255 133,133,133,255")]
    [InlineData(FormFieldKind.CheckBox, "dark off", "59,59,59,255 98,98,98,255")]
    [InlineData(FormFieldKind.CheckBox, "checked off", "245,245,245,173 118,118,118,77 255,255,255,153")]
    [InlineData(FormFieldKind.CheckBox, "mixed", "255,255,255,255 0,117,255,255 255,255,255,255")]
    [InlineData(FormFieldKind.CheckBox, "checked mixed", "255,255,255,255 0,117,255,255 255,255,255,255")]
    [InlineData(FormFieldKind.CheckBox, "checked dark", "59,59,59,255 153,200,255,255 59,59,59,255")]
    [InlineData(FormFieldKind.CheckBox, "checked dark off", "59,59,59,255 117,117,117,255 59,59,59,255")]
    [InlineData(FormFieldKind.Radio, "", "255,255,255,255 118,118,118,255")]
    [InlineData(FormFieldKind.Radio, "checked", "255,255,255,255 0,117,255,255 0,117,255,255")]
    [InlineData(FormFieldKind.Radio, "checked off", "245,245,245,173 118,118,118,77 118,118,118,77")]
    [InlineData(FormFieldKind.Radio, "checked dark off", "59,59,59,255 117,117,117,255 117,117,117,255")]
    [InlineData(FormFieldKind.Range, "", "239,239,239,255 0,117,255,255 118,118,118,128 0,117,255,255")]
    [InlineData(FormFieldKind.Range, "off", "239,239,239,77 203,203,203,255 118,118,118,77 203,203,203,255")]
    [InlineData(FormFieldKind.Range, "dark off", "54,54,54,255 117,117,117,255 98,98,98,255 117,117,117,255")]
    public void Each_state_of_a_control_has_Chromes_colours(FormFieldKind kind, string state, string colours)
    {
        RecordingDrawingContext context = PaintItems(
            null,
            new FormFieldItem(null, kind, new DisplayRect(10, 10, 60, 16), Rgb(255, 0, 0))
            {
                IsChecked = state.Contains("checked"),
                IsIndeterminate = state.Contains("mixed"),
                IsDisabled = state.Contains("off"),
                UsesDarkScheme = state.Contains("dark"),
                // A disabled control does not show the page's.
                HasAccentColor = state.Contains("off"),
                Value = 0.5f,
            }
        );

        Assert.Equal(colours, string.Join(' ', context.Rects.Select(r => $"{r.Color.R},{r.Color.G},{r.Color.B},{r.Color.A}")));
    }

    // Read from Chrome 150's pixels at eight times the size: the largest square that fits, the border inside its edge.
    [Fact]
    public void Check_boxes_and_radio_buttons_have_Chromes_shapes()
    {
        FormFieldItem Field(FormFieldKind kind, bool isChecked, bool isMixed = false) =>
            new(null, kind, new DisplayRect(10, 10, 15, 13), Rgb(0, 0, 0)) { IsChecked = isChecked, IsIndeterminate = isMixed };
        string Shapes(FormFieldItem field, out RecordingDrawingContext context) =>
            string.Join(
                '\n',
                (context = PaintItems(null, field)).Rects.Select(r =>
                    FormattableString.Invariant(
                        $"{r.Op} {r.X:0.##},{r.Y:0.##} {r.W:0.##}x{r.H:0.##} {r.Radius:0.##} {r.Thickness:0.##}"
                    )
                )
            );

        Assert.Equal(
            "FillRoundedRect 11.2,10.2 12.6x12.6 2 0\nDrawRoundedRect 11,10 13x13 2.5 1",
            Shapes(Field(FormFieldKind.CheckBox, isChecked: false), out _)
        );
        Assert.Equal(
            "FillRoundedRect 11.2,10.2 12.6x12.6 2 0\nFillRoundedRect 11,10 13x13 2 0\nStrokePath 13.6,12.6 7.8x6.5 0 2.08",
            Shapes(Field(FormFieldKind.CheckBox, isChecked: true), out RecordingDrawingContext mark)
        );
        (float X, float Y)[] corners = [(13.6f, 16.5f), (16.2f, 19.1f), (21.4f, 12.6f)];
        foreach (((float X, float Y) expected, (float X, float Y) actual) in corners.Zip(Assert.Single(mark.PathPoints)))
        {
            Near(expected.X, actual.X);
            Near(expected.Y, actual.Y);
        }
        Assert.EndsWith(
            "\nFillRoundedRect 11,10 13x13 2 0\nFillRoundedRect 13.6,15.5 7.8x2 1 0",
            Shapes(Field(FormFieldKind.CheckBox, isChecked: true, isMixed: true), out _)
        );
        Assert.Equal(
            "FillEllipse 11.2,10.2 12.6x12.6 0 0\nDrawEllipse 11.5,10.5 12x12 0 1\nFillEllipse 13.6,12.6 7.8x7.8 0 0",
            Shapes(Field(FormFieldKind.Radio, isChecked: true), out _)
        );
    }

    // Chrome 159: 13 px at 1.25 are 16 device pixels, of which it takes 15.
    [Theory]
    [InlineData(1, 13, 13, 8, 13)]
    [InlineData(1.25f, 13, 13, 8, 12)]
    [InlineData(1.5f, 13, 13, 8, 13)]
    [InlineData(1.75f, 15, 15, 8, 14)]
    [InlineData(1.25f, 20, 13, 12, 12)]
    public void Check_boxes_and_radio_buttons_are_whole_css_pixels_large(
        float scale,
        float width,
        float height,
        float left,
        float size
    )
    {
        RecordingDrawingContext Paint(FormFieldKind kind) =>
            PaintItems(
                new WebPaintOptions { DeviceScale = scale },
                new FormFieldItem(null, kind, new DisplayRect(8, 8, width, height), Rgb(0, 0, 0)) { IsChecked = true }
            );

        NearRect(
            new DisplayRect(left, 8, size, size),
            Assert.Single(Paint(FormFieldKind.CheckBox).Rects, r => r.Color == ChromeAccent)
        );
        NearRect(
            new DisplayRect(left + 0.5f, 8.5f, size - 1, size - 1),
            Assert.Single(Paint(FormFieldKind.Radio).Rects, r => r.Op == "DrawEllipse")
        );
    }

    // Chromium 159's swatch of a colour input in device pixels: its left and top, and the width of its border, all whole.
    [Theory]
    [InlineData(1, 2, 4, 1)]
    [InlineData(1.1f, 2, 4, 1)]
    [InlineData(1.25f, 3, 5, 1)]
    [InlineData(1.5f, 3, 6, 1)]
    [InlineData(1.75f, 4, 7, 1)]
    [InlineData(2, 4, 8, 2)]
    public void A_colour_swatch_lies_on_device_pixels(float scale, float left, float top, float line)
    {
        RecordingDrawingContext context = PaintItems(
            new WebPaintOptions { DeviceScale = scale },
            new FormFieldItem(null, FormFieldKind.Color, new DisplayRect(0, 0, 40, 20), Rgb(0, 0, 0)) { Text = "#ff0000" }
        );

        RecordingDrawingContext.RecordedRect frame = Assert.Single(context.Rects, r => r.Color == new Color(119, 119, 119));
        RecordingDrawingContext.RecordedRect fill = Assert.Single(context.Rects, r => r.Color == Red);
        Near(left, frame.X * scale);
        Near(top, frame.Y * scale);
        Near(left + line, fill.X * scale);
        Near(top + line, fill.Y * scale);
        Near(frame.W * scale - 2 * line, fill.W * scale);
        Near(frame.H * scale - 2 * line, fill.H * scale);
        Near(MathF.Round(frame.W * scale), frame.W * scale);
        Near(MathF.Round(frame.H * scale), frame.H * scale);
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
        FormFieldItem Field(bool isChecked, bool isDisabled, bool isMixed = false) =>
            new(null, kind, new DisplayRect(10, 10, 60, 16), Rgb(grey, grey, grey))
            {
                IsChecked = isChecked,
                IsIndeterminate = isMixed,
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

        // A box without its mark shows no accent, one that is only indeterminate keeps its own palette, and a disabled control
        // has no accent.
        Color own = darkScheme ? dark : light;
        if (!isTrack)
            Assert.Contains(PaintItems(null, Field(isChecked: false, isDisabled: false)).Rects, r => r.Color == own);
        if (kind == FormFieldKind.CheckBox)
            Assert.Equal(own, PaintItems(null, Field(isChecked: false, isDisabled: false, isMixed: true)).Rects[^1].Color);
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
            "<textarea id=t style='position:absolute;left:0;top:0;box-sizing:content-box;width:100px;height:10px;padding:5px;border:0;font:10px/10px a'>a\nb\nc</textarea>"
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
            new FormFieldItem(null, FormFieldKind.Range, range, Rgb(0, 0, 0)) { Value = 0.3f },
            new FormFieldItem(null, FormFieldKind.Select, select, Rgb(0, 0, 0))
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

    [Theory]
    [InlineData(1, 21, 19, 2)]
    [InlineData(1.25f, 21, 19.6f, 1.6f)]
    [InlineData(2, 21, 19.5f, 1)]
    public void A_selects_arrow_is_two_device_pixels_thick_with_its_middle_on_one(
        float scale,
        float height,
        float top,
        float thickness
    )
    {
        RecordingDrawingContext context = PaintItems(
            new WebPaintOptions { DeviceScale = scale },
            new FormFieldItem(null, FormFieldKind.Select, new DisplayRect(0, 11, 100, height), Rgb(0, 0, 0))
        );

        RecordingDrawingContext.RecordedRect arrow = Assert.Single(context.Rects, r => r.Op == "StrokePath");
        Near(thickness, arrow.Thickness);
        Near(top, arrow.Y);
        Near(4, arrow.H);
    }

    [Fact]
    public void Controls_from_right_to_left_begin_at_their_right()
    {
        var range = new DisplayRect(0, 0, 116, 16);
        var select = new DisplayRect(0, 40, 100, 20);
        var bar = new DisplayRect(200, 0, 102, 16);
        RecordingDrawingContext context = PaintItems(
            null,
            new FormFieldItem(null, FormFieldKind.Range, range, Rgb(0, 0, 0)) { Value = 0.3f, IsRightToLeft = true },
            new FormFieldItem(null, FormFieldKind.Select, select, Rgb(0, 0, 0)) { IsRightToLeft = true }
        );

        RecordingDrawingContext.RecordedRect thumb = Assert.Single(context.Rects, r => r.Op == "FillEllipse");
        float centre = thumb.X + thumb.W / 2;
        Near(16 / 2f + 0.7f * (116 - 16), centre);
        RecordingDrawingContext.RecordedRect track = Assert.Single(
            context.Rects,
            r => r.Op == "FillRoundedRect" && r.Color == ChromeAccent
        );
        Near(centre, track.X);
        Near(115, track.Right());
        RecordingDrawingContext.RecordedRect arrow = Assert.Single(context.Rects, r => r.Op == "StrokePath");
        Near(4, arrow.X);

        foreach (FormFieldKind kind in (FormFieldKind[])[FormFieldKind.Progress, FormFieldKind.Meter])
        foreach ((float value, float filled) in ((float, float)[])[(0.3f, 31), (1, 102), (0, 0)])
        {
            RecordingDrawingContext.RecordedRect[] fromLeft = Fills(kind, value, isRightToLeft: false);
            RecordingDrawingContext.RecordedRect[] fromRight = Fills(kind, value, isRightToLeft: true);

            Assert.Equal(filled > 0 ? 2 : 1, fromRight.Length);
            Near(filled > 0 ? filled : bar.Width, fromRight[^1].W);
            Near(bar.Right, fromRight[^1].Right());
            Near(bar.X, fromLeft[^1].X);
            Near(fromLeft[^1].W, fromRight[^1].W);
        }

        RecordingDrawingContext.RecordedRect[] Fills(FormFieldKind kind, float value, bool isRightToLeft)
        {
            var item = new FormFieldItem(null, kind, bar, Rgb(0, 0, 0)) { Value = value, IsRightToLeft = isRightToLeft };
            return [.. PaintItems(null, item).Rects.Where(r => r.Op == "FillRectangle")];
        }
    }
}
