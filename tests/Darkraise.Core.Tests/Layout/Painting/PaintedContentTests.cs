using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class PaintedContentTests
{
    private static readonly DisplayColor Red = new(1, 0, 0, 1);

    [Fact]
    public void Text_runs_carry_their_advances_baseline_and_colour()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><p style='margin:0;font-size:16px;color:rgb(255,0,0);word-spacing:4px'>ab cd</p></body>"
        );
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        Assert.Equal("ab cd", run.Text);
        Assert.Equal(0, run.X);
        Assert.Equal(13, run.Baseline);
        Assert.Equal([16f, 16, 20, 16, 16], run.Advances);
        Assert.Equal(84, run.Width);
        Assert.Equal(Red, run.Color);
        Assert.Equal("p", run.Element?.LocalName);
    }

    [Fact]
    public void Justified_lines_spread_their_spaces_in_the_advances()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><p style='margin:0;width:100px;text-align:justify'>aa bb cc</p></body>"
        );
        // The space ending the line hangs: the rest fills the line.
        TextRunItem first = list.Items.OfType<TextRunItem>().First();
        Assert.Equal("aa bb", first.Text);
        Assert.Equal(100, first.Width, 0.01f);
    }

    [Fact]
    public void Underlines_go_under_the_text_and_line_throughs_over_it()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><p style='margin:0;text-decoration:underline line-through red wavy'>ab</p></body>"
        );
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        DecorationItem[] lines = [.. list.Items.OfType<DecorationItem>()];
        Assert.Equal(2, lines.Length);
        Assert.True(Paint.IndexOf(list, lines[0]) < Paint.IndexOf(list, run));
        Assert.True(Paint.IndexOf(list, lines[1]) > Paint.IndexOf(list, run));
        Assert.True(lines[0].Bounds.Y >= run.Baseline);
        Assert.True(lines[1].Bounds.Y < run.Baseline);
        Assert.All(lines, line => Assert.Equal(32, line.Bounds.Width));
        Assert.All(lines, line => Assert.Equal(DecorationLineStyle.Wavy, line.Style));
        Assert.All(lines, line => Assert.Equal(Red, line.Color));
    }

    // Chrome 150 frames an image without a source with one device pixel of #C0C0C0, unless it says what it would show or has
    // no room for a frame.
    [Theory]
    [InlineData("width=20 height=10", 1, 1)]
    [InlineData("width=20 height=10 alt=''", 1, 1)]
    [InlineData("width=20 height=10", 1.25, 1)]
    [InlineData("width=20 height=10 alt=a", 1, 0)]
    [InlineData("width=20 height=2", 1, 0)]
    public void An_image_without_a_source_is_a_thin_frame(string attributes, double ratio, int count)
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><img style='display:block' {attributes}>",
            devicePixelRatio: ratio
        );
        BorderItem[] frames = [.. list.Items.OfType<BorderItem>()];
        Assert.Equal(count, frames.Length);
        Assert.All(frames, frame => Assert.Equal(new DisplayRect(0, 0, 20, 10), frame.Bounds));
        Assert.All(frames, frame => Assert.Equal((float)(1 / ratio), frame.Top.Width));
        Assert.All(frames, frame => Assert.Equal(192 / 255f, frame.Top.Color.R));
    }

    [Fact]
    public void The_frame_of_an_image_without_a_source_is_cut_by_its_round_corners()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><img style='display:block;border-radius:50%' width=40 height=40>"
        );
        Paint.AssertBalanced(list);
        int frame = list.Items.ToList().FindIndex(item => item is BorderItem);
        var clip = Assert.IsType<PushClipItem>(list.Items[frame - 1]);
        Assert.Equal((new DisplayRect(0, 0, 40, 40), 20f), (clip.Bounds, clip.Radii.TopLeft.X));
        Assert.IsType<PopItem>(list.Items[frame + 1]);
    }

    // Chrome 150's lines for the box font (ascent 0.8 em): a tenth of the font size thick, rounded down, at least 1 px.
    [Theory]
    [InlineData(10, 1, 1, 1)]
    [InlineData(15, 1, 1, 1)]
    [InlineData(20, 2, 1, 2)]
    [InlineData(30, 3, 2, 3)]
    public void Decoration_lines_take_their_thickness_and_place_from_the_font_size(
        int size,
        int thickness,
        int under,
        int through
    )
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><p style='margin:0;font-size:{size}px;text-decoration:underline line-through'>ab</p></body>"
        );
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        DecorationItem[] lines = [.. list.Items.OfType<DecorationItem>()];
        Assert.Equal((run.Baseline + under, (float)thickness), (lines[0].Bounds.Y, lines[0].Bounds.Height));
        Assert.Equal(run.Baseline - size * 0.8f / 3 - through / 2f, lines[1].Bounds.Y, 0.3f);
        Assert.Equal(thickness, lines[1].Bounds.Height);
    }

    // Chrome 150's lines for the box font at --force-device-scale-factor, in device pixels: how far each one's top is from
    // the baseline, and its thickness.
    [Theory]
    [InlineData(24, 1.0, "auto", 2, -21, -8, 2)]
    [InlineData(16, 1.25, "auto", 1, -18, -6, 2)]
    [InlineData(16, 1.5, "auto", 2, -21, -8, 2)]
    [InlineData(16, 1.75, "auto", 2, -24, -9, 2)]
    [InlineData(24, 2.0, "auto", 3, -42, -15, 4)]
    [InlineData(16, 1.25, "1.5px", 1, -18, -6, 2)]
    [InlineData(16, 1.75, "1.5px", 2, -25, -9, 3)]
    [InlineData(24, 1.0, "6px", 3, -25, -9, 6)]
    [InlineData(24, 1.0, "from-font", 1, -20, -7, 1)]
    [InlineData(24, 2.0, "from-font", 2, -40, -14, 2)]
    public void Decoration_lines_are_whole_device_pixels(
        int size,
        double ratio,
        string thickness,
        int under,
        int over,
        int through,
        int height
    )
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><p style='margin:0;font-size:{size}px;text-decoration:underline overline line-through;text-decoration-thickness:{thickness}'>ab</p></body>",
            devicePixelRatio: ratio
        );
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        DecorationItem[] lines = [.. list.Items.OfType<DecorationItem>()];
        Assert.Equal([under, over, through], lines.Select(line => (int)Math.Floor((line.Bounds.Y - run.Baseline) * ratio + 0.5)));
        Assert.All(lines, line => Assert.Equal(height, line.Bounds.Height * ratio, 0.001));
    }

    // Chrome 150 rounds text-underline-offset in device pixels: 3.3px are 4 of them at 1.25 and 7 at 2.
    [Theory]
    [InlineData(1.0, 3)]
    [InlineData(1.25, 4)]
    [InlineData(1.75, 6)]
    [InlineData(2.0, 7)]
    public void An_underline_offset_is_whole_device_pixels(double ratio, int offset)
    {
        (_, DisplayList list) = Paint.Load(
            "<p style='font-size:16px;text-decoration:underline;text-underline-offset:3.3px'>ab</p>",
            devicePixelRatio: ratio
        );
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        DecorationItem line = Assert.Single(list.Items.OfType<DecorationItem>());
        Assert.Equal(offset, (line.Bounds.Y - run.Baseline) * ratio, 0.001);
    }

    [Fact]
    public void Native_controls_paint_no_css_background()
    {
        (_, DisplayList list) = Paint.Load(
            "<input type=range style='background:red'><input type=checkbox style='background:red'><input type=radio style='background:red'>"
        );
        Assert.Equal(3, list.Items.OfType<FormFieldItem>().Count());
        Assert.DoesNotContain(list.Items.OfType<FillItem>(), fill => fill.Color == Red);
    }

    // Without a native appearance a field has the page's box and no part of the user agent's.
    [Theory]
    [InlineData("<input type=checkbox style='appearance:none;width:9px;height:9px;background:red'>")]
    [InlineData("<select style='appearance:none;background:red'><option>x</select>")]
    public void A_field_of_the_pages_own_paints_its_background_alone(string html)
    {
        (_, DisplayList list) = Paint.Load(html);
        Assert.Empty(list.Items.OfType<FormFieldItem>());
        Assert.Contains(list.Items.OfType<FillItem>(), fill => fill.Color == Red);
    }

    [Fact]
    public void A_file_input_paints_its_button_and_label()
    {
        (_, DisplayList list) = Paint.Load("<body style='margin:0'><input type=file disabled>");
        Assert.Equal(["Choose File", "No file chosen"], list.Items.OfType<TextRunItem>().Select(run => run.Text));
        AssertColor(Grey(216, 0.44f), list.Items.OfType<FillItem>().Last().Color);
        BorderItem frame = Assert.Single(list.Items.OfType<BorderItem>());
        Assert.Equal((1f, BorderLineStyle.Solid), (frame.Top.Width, frame.Top.Style));
        AssertColor(Grey(118, 0.3f), frame.Top.Color);
    }

    // Chromium 159's button in device pixels at a display's scale, where its border is whole ones: the button's size, the left
    // of its text and of the label, and their baseline.
    [Theory]
    [InlineData(1, 170, 20, 8, 174, 14)]
    [InlineData(1.25, 211.5f, 24.5f, 9.5f, 216.5f, 17.25f)]
    [InlineData(1.5, 255, 30, 12, 261, 21.5f)]
    [InlineData(1.75, 296.5f, 34.5f, 13.5f, 303.5f, 24.75f)]
    public void A_file_inputs_button_has_a_border_of_whole_device_pixels(
        double scale,
        float width,
        float height,
        float text,
        float label,
        float baseline
    )
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><input type=file style='display:block;font-size:14px'>",
            devicePixelRatio: scale
        );
        float ratio = (float)scale;
        DisplayRect button = list.Items.OfType<FillItem>().Last().Bounds;
        Assert.Equal(width, button.Width * ratio, 0.01f);
        Assert.Equal(height, button.Height * ratio, 0.01f);
        TextRunItem[] runs = [.. list.Items.OfType<TextRunItem>()];
        Assert.Equal(2, runs.Length);
        Assert.Equal(text, runs[0].X * ratio, 0.01f);
        Assert.Equal(label, runs[1].X * ratio, 0.01f);
        Assert.All(runs, run => Assert.Equal(baseline, run.Baseline * ratio, 0.01f));
    }

    // Where Chromium 159 puts the button of a file input, the texts of both and their baseline, for rules of the input and of
    // the button: the button's left, top, width and height, the left of its text and of the words, and the baseline.
    [Theory]
    [InlineData("line-height:50px", "", 0, 15, 170, 20, 8, 174, 29)]
    [InlineData("text-indent:120px;text-align:right", "", 120, 0, 170, 20, 128, 294, 14)]
    [InlineData("", "padding:5px 20px", 0, 0, 198, 28, 22, 202, 18)]
    [InlineData("", "margin:3px 20px 7px 10px", 10, 3, 170, 20, 18, 200, 17)]
    [InlineData("", "margin:-10px 0", 0, -3, 170, 20, 8, 170, 11)]
    [InlineData("", "border:0", 0, 0, 166, 16, 6, 170, 12)]
    [InlineData("", "width:200px;height:50px", 0, 0, 200, 50, 23, 204, 29)]
    [InlineData("", "width:250px;text-align:right", 0, 0, 250, 20, 88, 254, 14)]
    [InlineData("", "width:250px;text-align:left;text-indent:5px", 0, 0, 250, 20, 13, 254, 14)]
    [InlineData("", "height:10px", 0, 0, 170, 10, 8, 174, 14)]
    [InlineData("", "font-size:40px", 0, 0, 456, 46, 8, 460, 35)]
    [InlineData("", "letter-spacing:10px;text-transform:uppercase;text-indent:5px", 0, 0, 285, 20, 13, 289, 14)]
    [InlineData("", "appearance:none;line-height:50px", 0, 0, 170, 56, 8, 174, 32)]
    [InlineData("width:400px", "width:50%;padding:0 10%", 0, 0, 200, 18, 42, 204, 13)]
    [InlineData("width:400px;padding:0 50px", "", 50, 0, 170, 20, 58, 224, 14)]
    [InlineData("font-size:20px;line-height:30px", "font:inherit", 0, 2, 236, 26, 8, 240, 21)]
    [InlineData("font-size:20px;line-height:30px", "font:inherit;border:0", 0, 0, 232, 32, 6, 236, 22)]
    public void A_file_inputs_button_follows_its_own_rules(
        string input,
        string button,
        float x,
        float y,
        float width,
        float height,
        float text,
        float label,
        float baseline
    )
    {
        (_, DisplayList list) = Paint.Load(
            "<style>body { margin: 0 } input { display: block; margin: 0; padding: 0; font-size: 14px; "
                + $"{input} }} ::file-selector-button {{ {button} }}</style><input type=file>"
        );
        DisplayRect bounds = list.Items.OfType<FillItem>().Last().Bounds;
        Assert.Equal(x, bounds.X, 0.01f);
        Assert.Equal(y, bounds.Y, 0.01f);
        Assert.Equal(width, bounds.Width, 0.01f);
        Assert.Equal(height, bounds.Height, 0.01f);
        TextRunItem[] runs = [.. list.Items.OfType<TextRunItem>()];
        Assert.Equal(2, runs.Length);
        Assert.Equal(text, runs[0].X, 0.01f);
        Assert.Equal(label, runs[1].X, 0.01f);
        Assert.All(runs, run => Assert.Equal(baseline, run.Baseline, 0.01f));
        Paint.AssertBalanced(list);
    }

    [Fact]
    public void A_file_inputs_button_is_painted_in_its_own_style()
    {
        (_, DisplayList list) = Paint.Load(
            "<style>input { color: blue } input::-webkit-file-upload-button { opacity: 0.5; color: red; background: lime; "
                + "border: 1px solid red; text-decoration: underline }</style><input type=file>"
        );
        TextRunItem[] runs = [.. list.Items.OfType<TextRunItem>()];
        Assert.Equal(["Choose File", "No file chosen"], runs.Select(run => run.Text));
        AssertColor(Red, runs[0].Color);
        AssertColor(new DisplayColor(0, 0, 1, 1), runs[1].Color);
        AssertColor(new DisplayColor(0, 1, 0, 1), list.Items.OfType<FillItem>().Last().Color);
        Assert.Single(list.Items.OfType<DecorationItem>());
        Assert.Contains(Paint.Enclosing(list, runs[0]), item => item is PushOpacityItem { Opacity: 0.5f });
        Assert.DoesNotContain(Paint.Enclosing(list, runs[1]), item => item is PushOpacityItem);
    }

    [Fact]
    public void A_hidden_button_of_a_file_input_keeps_its_place()
    {
        (_, DisplayList list) = Paint.Load(
            "<style>input { font-size: 14px; margin: 0 } body { margin: 0 } ::file-selector-button { visibility: hidden }</style>"
                + "<input type=file>"
        );
        TextRunItem label = Assert.Single(list.Items.OfType<TextRunItem>());
        Assert.Equal(("No file chosen", 174f), (label.Text, label.X));
        Assert.Empty(list.Items.OfType<BorderItem>());
    }

    // A button larger than the input shows as far as the input's border, over its padding.
    [Fact]
    public void A_file_input_clips_its_button_at_its_padding_box()
    {
        (_, DisplayList list) = Paint.Load(
            "<!doctype html><style>body { margin: 0 } input { display: block; margin: 0; border: 4px solid green; padding: 10px; width: 100px; "
                + "font-size: 14px } ::file-selector-button { margin: -20px 0 0 -20px; border: 0; width: 300px }</style>"
                + "<input type=file>"
        );
        FillItem button = list.Items.OfType<FillItem>().Last();
        Assert.Equal(new DisplayRect(-6, 13, 300, 16), button.Bounds);
        var clip = Assert.IsType<PushClipItem>(Assert.Single(Paint.Enclosing(list, button)));
        Assert.Equal(new DisplayRect(4, 4, 120, 35), clip.Bounds);
    }

    // As in Chrome 150, where only text-indent does anything to the button.
    [Fact]
    public void A_file_inputs_label_has_the_case_and_spacing_of_its_style()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'>"
                + "<input type=file style='font-size:20px;text-indent:30px;letter-spacing:10px;text-transform:uppercase'>"
        );
        TextRunItem[] runs = [.. list.Items.OfType<TextRunItem>()];
        Assert.Equal(["Choose File", "NO FILE CHOSEN"], runs.Select(run => run.Text));
        Assert.Equal([38f, 270], runs.Select(run => run.X));
        Assert.All(runs[0].Advances, advance => Assert.Equal(20, advance));
        Assert.All(runs[1].Advances, advance => Assert.Equal(30, advance));
    }

    // Where Chrome 150 starts the text of a field 300 px wide, and how far its characters of 20 px advance. The dots of a
    // password have no case, spaces at the end have room, and a drop-down's text begins 4 px in and has 20 px less room.
    [Theory]
    [InlineData("<input id=f value=save10>", "text-transform:uppercase;letter-spacing:12px;text-indent:30px", "SAVE10", 30, 32)]
    [InlineData("<input id=f value=abcd>", "letter-spacing:10px;text-align:right", "abcd", 180, 30)]
    [InlineData("<input id=f value=abcd>", "text-indent:-30px;text-align:center", "abcd", 95, 20)]
    [InlineData("<input id=f value='ab  '>", "text-align:right", "ab  ", 220, 20)]
    [InlineData(
        "<input id=f value=\u0633\u0644\u0627\u0645>",
        "letter-spacing:10px;text-align:right",
        "\u0633\u0644\u0627\u0645",
        220,
        20
    )]
    [InlineData("<input id=f placeholder=abcd>", "letter-spacing:10px;text-align:center", "abcd", 90, 30)]
    [InlineData("<input id=f type=password value=ab>", "letter-spacing:10px;text-transform:uppercase", "\u2022\u2022", 0, 30)]
    [InlineData("<select id=f><option>abcd</select>", "letter-spacing:10px;text-align:right", "abcd", 164, 30)]
    [InlineData("<select id=f><option>abcd</select>", "text-indent:10%;text-transform:capitalize", "Abcd", 32, 20)]
    [InlineData("<select id=f size=3><option>abcd</select>", "text-indent:30px;text-transform:uppercase", "ABCD", 32, 20)]
    public void A_fields_text_has_the_case_spacing_and_indent_of_its_style(
        string html,
        string style,
        string text,
        float x,
        float advance
    )
    {
        (WebPage page, _) = WebInteraction.Open(
            "<style>body { margin: 0 } #f { display: block; margin: 0; border: 0; padding: 0; width: 300px; font: 20px WebBox; "
                + $"{style} }}</style>{html}"
        );
        using (page)
        {
            TextRunItem run = Assert.Single(page.Frame!.Items.OfType<TextRunItem>());
            Assert.Equal(text, run.Text);
            Assert.Equal(x, run.X, 0.01f);
            Assert.All(run.Advances, actual => Assert.Equal(advance, actual, 0.01f));
        }
    }

    // Lines of 100 px: text-indent moves the first one alone, a word that goes on in the next has its capital in the first, and
    // of the spaces that end a line only those it wraps at do not count.
    [Theory]
    [InlineData("text-align:right", "a \nbb ccc ", new[] { "a ", "bb", "ccc " }, new[] { 60f, 60, 20 })]
    [InlineData("text-indent:20px;text-align:center", "ab\ncd", new[] { "ab", "cd" }, new[] { 40f, 30 })]
    [InlineData("text-indent:20px hanging each-line", "ab cdef\ngh", new[] { "ab", "cdef", "gh" }, new[] { 0f, 20, 20 })]
    [InlineData("text-transform:capitalize", "abcdefgh ij", new[] { "Abcde", "fgh", "Ij" }, new[] { 0f, 0, 0 })]
    public void A_text_areas_lines_are_those_of_its_text_as_shown(string style, string text, string[] lines, float[] starts)
    {
        (WebPage page, _) = WebInteraction.Open(
            "<style>body { margin: 0 } textarea { display: block; border: 0; padding: 0; width: 100px; height: 100px; "
                + $"overflow: hidden; font: 20px WebBox; {style} }}</style><textarea>{text}</textarea>"
        );
        using (page)
        {
            TextRunItem[] runs = [.. page.Frame!.Items.OfType<TextRunItem>()];
            Assert.Equal(lines, runs.Select(run => run.Text));
            Assert.Equal(starts, runs.Select(run => run.X));
        }
    }

    // A click finds its place in the value by them: both letters of a capital sharp s stand for the one character.
    [Fact]
    public void The_letters_case_mapping_makes_of_a_fields_character_keep_its_place()
    {
        (WebPage page, _) = WebInteraction.Open(
            "<style>input, textarea { font: 20px WebBox; text-transform: uppercase } "
                + "textarea { width: 100px; height: 500px; border: 0; padding: 0; overflow: hidden }</style>"
                + $"<input value=a\u00DFb><textarea>{new string('a', 99)}\u00DFb</textarea>"
        );
        using (page)
        {
            TextRunItem[] runs = [.. page.Frame!.Items.OfType<TextRunItem>()];
            Assert.Equal(("ASSB", "SSB"), (runs[0].Text, runs[^1].Text));
            Assert.Equal([0, 1, 1, 2], runs[0].Offsets!);
            Assert.Equal([99, 99, 100], runs[^1].Offsets!);
        }
    }

    // In Chrome 150 the lines are as long as the text with its spacing, and have its shadows.
    [Fact]
    public void A_fields_text_has_the_decorations_and_shadows_of_its_style()
    {
        (WebPage page, _) = WebInteraction.Open(
            "<style>input { font: 20px WebBox; word-spacing: 10px; text-decoration: underline line-through; "
                + "text-shadow: 1px 2px red }</style><input value='a b'>"
        );
        using (page)
        {
            DisplayList list = page.Frame!;
            TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
            Assert.Equal([20f, 30, 20], run.Advances);
            Assert.Equal(new TextShadow(1, 2, 0, Red), Assert.Single(run.Shadows));
            DecorationItem[] lines = [.. list.Items.OfType<DecorationItem>()];
            Assert.Equal(2, lines.Length);
            Assert.True(Paint.IndexOf(list, lines[0]) < Paint.IndexOf(list, run));
            Assert.True(Paint.IndexOf(list, lines[1]) > Paint.IndexOf(list, run));
            Assert.All(lines, line => Assert.Equal((run.X, 70f), (line.Bounds.X, line.Bounds.Width)));
            Assert.All(lines, line => Assert.Equal(run.Shadows, line.Shadows));
        }
    }

    private static DisplayColor Grey(int level, float alpha = 1) => new(level / 255f, level / 255f, level / 255f, alpha);

    // Chrome 150's fills and lines, light and dark.
    [Theory]
    [InlineData("<input id=c>", false, 255, 1, 118, 1)]
    [InlineData("<input id=c type=search>", false, 255, 1, 118, 1)]
    [InlineData("<input id=c type=number>", false, 255, 1, 118, 1)]
    [InlineData("<input id=c type=date>", false, 255, 1, 118, 1)]
    [InlineData("<textarea id=c></textarea>", false, 255, 1, 118, 1)]
    [InlineData("<select id=c><option>a</select>", false, 255, 1, 118, 1)]
    [InlineData("<button id=c>a</button>", false, 239, 1, 118, 1)]
    [InlineData("<input id=c type=submit>", false, 239, 1, 118, 1)]
    [InlineData("<input id=c type=color>", false, 239, 1, 118, 1)]
    [InlineData("<input id=c disabled>", false, 245, 0.678f, 118, 0.3f)]
    [InlineData("<button id=c disabled>a</button>", false, 216, 0.44f, 118, 0.3f)]
    [InlineData("<input id=c>", true, 59, 1, 133, 1)]
    [InlineData("<select id=c><option>a</select>", true, 59, 1, 133, 1)]
    [InlineData("<button id=c>a</button>", true, 107, 1, 107, 1)]
    [InlineData("<input id=c disabled>", true, 59, 1, 98, 1)]
    [InlineData("<button id=c disabled>a</button>", true, 54, 1, 54, 1)]
    public void A_control_no_rule_draws_has_the_browsers_frame(
        string control,
        bool dark,
        int fill,
        float fillAlpha,
        int line,
        float lineAlpha
    )
    {
        (_, DisplayList list) = Paint.Load(
            $"<style>:root {{ color-scheme: {(dark ? "dark" : "light")} }} #c {{ width: 40px; height: 24px; box-sizing: border-box }}</style>"
                + control
        );
        FillItem inside = Paint.Single<FillItem>(list, "c");
        BorderItem frame = Paint.Single<BorderItem>(list, "c");
        AssertColor(Grey(fill, fillAlpha), inside.Color);
        AssertColor(Grey(line, lineAlpha), frame.Top.Color);
        Assert.Equal((1f, BorderLineStyle.Solid), (frame.Top.Width, frame.Top.Style));
        Assert.Equal((40f, 24f), (frame.Bounds.Width, frame.Bounds.Height));
        Assert.Equal(new CornerRadius(2.5f, 2.5f), frame.Radii.BottomRight);
        Assert.Equal((frame.Bounds, frame.Radii), (inside.Bounds, inside.Radii));
    }

    // As Chrome 150 tells a control it draws from one the page draws.
    [Theory]
    [InlineData("<input id=c style='padding:9px;color:red'>", true)]
    [InlineData("<input id=c style='border:revert;background:revert'>", true)]
    [InlineData("<input id=c style='background-repeat:repeat'>", true)]
    [InlineData("<button id=c style='box-shadow:0 0 0 3px red'></button>", true)]
    [InlineData("<input id=c style='box-shadow:0 0 0 3px red'>", false)]
    [InlineData("<input id=c style='border-radius:8px'>", false)]
    [InlineData("<input id=c style='border-style:inset'>", false)]
    [InlineData("<input id=c style='border-inline-color:red'>", false)]
    [InlineData("<input id=c style='background-image:none'>", false)]
    [InlineData("<input id=c style='background-color:var(--none)'>", false)]
    [InlineData("<input id=c style='appearance:none'>", false)]
    [InlineData("<style>button { background: none }</style><button id=c></button>", false)]
    public void A_rule_for_its_border_or_background_ends_a_controls_frame(string html, bool isFramed)
    {
        (_, DisplayList list) = Paint.Load(html);
        Assert.Equal(isFramed, Paint.Single<BorderItem>(list, "c").Top.Style == BorderLineStyle.Solid);
    }

    [Theory]
    [InlineData(1.25, 0.8f)]
    [InlineData(1.75, 0.5714f)]
    [InlineData(2, 1)]
    [InlineData(2.5, 0.8f)]
    public void A_controls_frame_is_whole_device_pixels_wide(double devicePixelRatio, float width)
    {
        (_, DisplayList list) = Paint.Load("<input id=c>", devicePixelRatio: devicePixelRatio);
        Assert.Equal(width, Paint.Single<BorderItem>(list, "c").Top.Width, 0.001f);
    }

    [Theory]
    [InlineData("<hr id=c>", 238)]
    [InlineData("<div id=c style='color:red;border:4px groove'></div>", 238)]
    [InlineData("<div id=c style='color:rgb(9,9,9);border:4px solid'></div>", 9)]
    [InlineData("<div id=c style='border:4px outset rgb(9,9,9)'></div>", 9)]
    public void A_bevel_in_the_colour_of_the_text_is_a_light_grey(string html, int level)
    {
        (_, DisplayList list) = Paint.Load(html);
        AssertColor(Grey(level), Paint.Single<BorderItem>(list, "c").Top.Color);
    }

    // What getComputedStyle gives in Chrome 150.
    [Theory]
    [InlineData("light", 239)]
    [InlineData("dark", 107)]
    public void A_fieldsets_border_follows_the_colour_scheme(string scheme, int level)
    {
        (_, DisplayList list) = Paint.Load($"<fieldset id=c style='color-scheme:{scheme}'></fieldset>");
        AssertColor(Grey(level), Paint.Single<BorderItem>(list, "c").Top.Color);
    }

    [Fact]
    public void An_ellipsis_replaces_the_text_that_does_not_fit()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div style='width:50px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis'>abcdefgh</div></body>"
        );
        TextRunItem[] runs = [.. list.Items.OfType<TextRunItem>()];
        Assert.Equal(["ab", "\u2026"], runs.Select(run => run.Text));
        Assert.Equal(32, runs[1].X);
    }

    [Fact]
    public void An_ellipsis_behind_an_inline_block_has_its_colour()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div style='color:blue;width:100px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis'>"
                + "<s style='color:lime'>aaa<i style='display:inline-block;width:20px;color:red'></i>aaaaa</s></div></body>"
        );
        TextRunItem run = list.Items.OfType<TextRunItem>().Single(run => run.Text == "\u2026");
        Assert.Equal((68, Red), (run.X, run.Color));
    }

    [Fact]
    public void Text_shadows_ride_on_their_run()
    {
        (_, DisplayList list) = Paint.Load("<p style='text-shadow:1px 2px 3px red, 0 0 blue'>a</p>");
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        Assert.Equal(2, run.Shadows.Count);
        Assert.Equal(new TextShadow(1, 2, 3, Red), run.Shadows[0]);
    }

    [Fact]
    public void Decorations_have_the_shadows_of_the_text_they_are_on()
    {
        (_, DisplayList list) = Paint.Load("<u>a<b style='text-shadow:2px 2px 0 red'>b</b></u>");
        DecorationItem[] lines = [.. list.Items.OfType<DecorationItem>()];
        Assert.Equal(2, lines.Length);
        Assert.Empty(lines[0].Shadows);
        Assert.Equal(new TextShadow(2, 2, 0, Red), Assert.Single(lines[1].Shadows));
    }

    [Fact]
    public void Backgrounds_follow_background_clip_and_radii_shrink_to_fit()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=c style='padding:5px;border:2px solid black;width:20px;height:20px;background:red;background-clip:content-box'></div>
            <div id=r style='width:20px;height:10px;border-radius:20px;background:red'></div>
            </body>
            """
        );
        Assert.Equal(new DisplayRect(7, 7, 20, 20), Paint.Single<FillItem>(list, "c").Bounds);
        BorderItem border = Paint.Single<BorderItem>(list, "c");
        Assert.Equal(new DisplayRect(0, 0, 34, 34), border.Bounds);
        Assert.Equal(new BorderSide(2, BorderLineStyle.Solid, new DisplayColor(0, 0, 0, 1)), border.Top);
        Assert.Equal(new CornerRadius(5, 5), Paint.Single<FillItem>(list, "r").Radii.TopLeft);
    }

    [Fact]
    public void Outer_shadows_go_under_the_background_and_inset_ones_over_it()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=s style='width:20px;height:20px;border:1px solid;background:red;box-shadow:inset 1px 1px blue, 2px 3px 4px 5px green'></div></body>"
        );
        BoxShadowItem[] shadows = [.. list.Items.OfType<BoxShadowItem>()];
        int fill = Paint.IndexOf(list, Paint.Single<FillItem>(list, "s"));
        BoxShadowItem outer = Assert.Single(shadows, s => !s.IsInset);
        BoxShadowItem inset = Assert.Single(shadows, s => s.IsInset);
        Assert.True(Paint.IndexOf(list, outer) < fill && Paint.IndexOf(list, inset) > fill);
        Assert.Equal((2f, 3f, 4f, 5f), (outer.OffsetX, outer.OffsetY, outer.Blur, outer.Spread));
        Assert.Equal(new DisplayRect(0, 0, 22, 22), outer.Bounds);
        Assert.Equal(new DisplayRect(1, 1, 20, 20), inset.Bounds);
    }

    [Fact]
    public void The_body_background_goes_to_the_canvas()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='background:rgb(0,128,0)'><div style='height:20px'></div></body>",
            400,
            300
        );
        FillItem[] fills = [.. list.Items.OfType<FillItem>()];
        Assert.Equal(2, fills.Length);
        Assert.Equal(new DisplayColor(1, 1, 1, 1), fills[0].Color);
        Assert.Equal(new DisplayRect(0, 0, 400, 300), fills[1].Bounds);
        Assert.Equal("body", fills[1].Element?.LocalName);

        (_, list) = Paint.Load("<html style='color-scheme:dark'><body></body></html>");
        Assert.Equal(
            DisplayColor.Of(Darkraise.Css.Values.CssColor.FromBytes(18, 18, 18)),
            list.Items.OfType<FillItem>().First().Color
        );
    }

    [Fact]
    public void Images_fit_their_content_box()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><img id=i src='a.png' style='width:100px;height:50px;padding:1px;object-fit:contain;image-rendering:pixelated'></body>",
            images: element => element.Id == "i" ? new ImageSize(20, 20) : null
        );
        ImageItem image = Paint.Single<ImageItem>(list, "i");
        Assert.Equal("a.png", image.Source);
        Assert.Equal(new DisplayRect(1, 1, 100, 50), image.Clip);
        Assert.Equal(new DisplayRect(26, 1, 50, 50), image.Destination);
        Assert.Equal(ImageInterpolation.NearestNeighbor, image.Interpolation);
    }

    // Drawn controls, scrollbars and Chrome's near-black focus ring follow the used colour scheme, the element's own.
    [Fact]
    public void Controls_scrollbars_and_the_focus_ring_follow_the_colour_scheme()
    {
        (_, DisplayList list) = Paint.Load(
            "<style>:root { color-scheme: dark } #light { color-scheme: light } .ring { outline: auto 2px rgb(16, 16, 16) }</style>"
                + "<input id=a type=checkbox class=ring><div id=light><input id=b type=checkbox class=ring>"
                + "<div id=s style='overflow:auto;height:20px'><p style='height:90px'>x</p></div></div>"
        );
        Assert.True(list.UsesDarkScheme);
        Assert.True(Paint.Single<FormFieldItem>(list, "a").UsesDarkScheme);
        Assert.False(Paint.Single<FormFieldItem>(list, "b").UsesDarkScheme);
        Assert.All(list.Items.OfType<PushScrollItem>(), scroll => Assert.False(scroll.UsesDarkScheme));
        Assert.Equal(new DisplayColor(1, 1, 1, 1), Paint.Single<BorderItem>(list, "a").Top.Color);
        Assert.Equal(16 / 255f, Paint.Single<BorderItem>(list, "b").Top.Color.R);
    }

    [Fact]
    public void List_markers_and_fields_paint_their_symbols()
    {
        (_, DisplayList list) = Paint.Load(
            "<ul><li>a</li><li style='list-style-type:square'>b</li></ul><input id=c type=checkbox checked disabled><input id=t value=x>"
        );
        Assert.Equal([MarkerShape.Disc, MarkerShape.Square], list.Items.OfType<MarkerItem>().Select(m => m.Shape));
        FormFieldItem check = Paint.Single<FormFieldItem>(list, "c");
        Assert.Equal(FormFieldKind.CheckBox, check.Kind);
        Assert.True(check.IsChecked && check.IsDisabled);
        Assert.Equal(13, check.Bounds.Width);
        Assert.Equal(FormFieldKind.TextField, Paint.Single<FormFieldItem>(list, "t").Kind);
    }

    // The background shows through the letters and lines of the box's own content, which keep their own colour.
    [Fact]
    public void A_background_clipped_to_text_is_drawn_through_the_text()
    {
        string[] shapes =
        [
            "<h1 id=h style='{0}'>x</h1>",
            "<h1 id=h style='{0}'><b><i>x</i></b></h1>",
            "<p><span id=h style='{0}'>x</span></p>",
            "<h1 id=h style='{0};display:flex'>x</h1>",
            "<h1 id=h style='{0};position:relative'><span style='display:inline-block'>x</span></h1>",
        ];
        foreach (string shape in shapes)
        {
            (_, DocumentLayout layout) = WebUnitLayout.Load(
                string.Format(
                    null,
                    shape,
                    "background:linear-gradient(red, blue) lime;color:transparent;background-clip:text;text-decoration:underline"
                ) + "<p>after</p>"
            );
            DisplayList list = layout.Paint();
            string[] kinds = [.. list.Items.Where(item => item.Element?.Id == "h").Take(4).Select(item => item.GetType().Name)];
            Assert.Equal(["PushTextClipItem", "FillItem", "PushTextClipItem", "GradientItem"], kinds);
            Assert.Equal(2, list.Items.Count(item => item is PopItem));
            foreach (PushTextClipItem clip in list.Items.OfType<PushTextClipItem>())
            {
                Assert.Equal("x", Assert.Single(clip.Shapes.OfType<TextRunItem>()).Text);
                // An inline block takes no line from the box around it.
                Assert.Equal(
                    shape.Contains("inline-block", StringComparison.Ordinal) ? 0 : 1,
                    clip.Shapes.OfType<DecorationItem>().Count()
                );
            }
            Assert.True(list.Items.OfType<TextRunItem>().Single(run => run.Text == "x").Color.IsTransparent);
            Assert.Empty(layout.Issues);
        }
    }

    [Fact]
    public void Only_the_layers_clipped_to_text_are_drawn_through_it()
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=d style='color:transparent;background:linear-gradient(red, red), linear-gradient(blue, blue) lime;"
                + "background-clip:text, padding-box'>x</div><div style='background-clip:text'>y</div>"
        );
        DisplayList list = layout.Paint();
        Assert.Equal(
            ["FillItem", "GradientItem", "PushTextClipItem", "GradientItem", "TextRunItem"],
            list.Items.Where(item => item.Element?.Id == "d").Select(item => item.GetType().Name)
        );
    }

    // Chrome shows nothing of a heading's gradient through a positioned span in it.
    [Fact]
    public void Text_painted_apart_from_its_box_lets_no_background_through()
    {
        (_, DisplayList list) = Paint.Load(
            "<h1 id=h style='background:lime;background-clip:text'>a<span style='position:relative'>b</span></h1>"
        );
        Assert.Equal(["a"], Paint.Single<PushTextClipItem>(list, "h").Shapes.OfType<TextRunItem>().Select(run => run.Text));
    }

    private static void AssertColor(DisplayColor expected, DisplayColor actual)
    {
        Assert.Equal(expected.R, actual.R, 0.003f);
        Assert.Equal(expected.G, actual.G, 0.003f);
        Assert.Equal(expected.B, actual.B, 0.003f);
        Assert.Equal(expected.A, actual.A, 0.003f);
    }

    // Each inline block asks whether the ellipsis hides it; reading the line for each would take minutes here.
    [Fact]
    public void Inline_blocks_after_an_ellipsis_are_hidden_however_many()
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>i { display: inline-block; width: 10px; height: 10px; background: red }</style>"
                + "<p style='width:50px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis'><i></i>abcd<i></i></p>"
        );
        LayoutBox line = layout.Root!;
        while (!line.ChildrenInline)
            line = line.Children[^1];
        LineFragment last = line.Lines![0].Fragments[^1];
        for (int i = 0; i < 200_000; i++)
        {
            var box = new LayoutBox(BoxKind.Atomic, last.Box.Style, last.Box.Element);
            line.Children.Add(box);
            line.Lines[0].Fragments.Add(last with { Box = box });
        }
        Assert.Single(layout.Paint().Items.OfType<FillItem>(), fill => fill.Color == Red);
    }

    [Fact]
    public void A_text_and_its_lines_take_its_fill_color()
    {
        (_, DisplayList list) = Paint.Load(
            "<ul style='color:red;-webkit-text-fill-color:currentcolor'><li style='text-decoration:underline'>a"
                + "<i style='-webkit-text-fill-color:blue;text-decoration:overline'>b<b style='color:lime'>c</b></i></ul>"
        );
        string Of(DisplayColor color) => $"{color.R}{color.G}{color.B}";
        Assert.Equal(
            ["a 100", "b 001", "c 001"],
            list.Items.OfType<TextRunItem>().Where(run => run.Text.Length == 1).Select(run => $"{run.Text} {Of(run.Color)}")
        );
        Assert.Equal(["100", "100", "001", "100", "001"], list.Items.OfType<DecorationItem>().Select(line => Of(line.Color)));
        Assert.Equal("100", Of(Assert.Single(list.Items.OfType<MarkerItem>()).Color));
    }
}
