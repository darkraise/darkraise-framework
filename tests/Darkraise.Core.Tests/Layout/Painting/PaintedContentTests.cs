using Darkraise.Layout;
using Darkraise.Layout.Painting;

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
        Assert.Equal(0.3f, list.Items.OfType<FillItem>().Last().Color.A, 0.01f);
        Assert.Equal(BorderLineStyle.Outset, Assert.Single(list.Items.OfType<BorderItem>()).Top.Style);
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
    public void Text_shadows_ride_on_their_run()
    {
        (_, DisplayList list) = Paint.Load("<p style='text-shadow:1px 2px 3px red, 0 0 blue'>a</p>");
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        Assert.Equal(2, run.Shadows.Count);
        Assert.Equal(new TextShadow(1, 2, 3, Red), run.Shadows[0]);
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

    // Letters are not clipped out of a background: text that would let it through takes its average colour instead.
    [Theory]
    [InlineData("background:linear-gradient(red, blue);color:transparent", 0.5f, 0, 0.5f, 1)]
    [InlineData("background:linear-gradient(red, blue);color:rgb(0 255 0 / 0.5)", 0.25f, 0.5f, 0.25f, 1)]
    [InlineData("background:linear-gradient(red, blue);color:lime", 0, 1, 0, 1)]
    [InlineData("background:blue;color:transparent", 0, 0, 1, 1)]
    [InlineData("background:linear-gradient(red, red), blue;color:transparent", 1, 0, 0, 1)]
    public void Text_over_a_background_clipped_to_it_takes_its_colour(string style, float r, float g, float b, float a)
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
                string.Format(null, shape, style + ";background-clip:text;text-decoration:underline") + "<p>after</p>"
            );
            DisplayList list = layout.Paint();
            Assert.DoesNotContain(list.Items, item => item.Element?.Id == "h" && item is FillItem or GradientItem);
            var expected = new DisplayColor(r, g, b, a);
            AssertColor(expected, list.Items.OfType<TextRunItem>().Single(run => run.Text == "x").Color);
            Assert.All(list.Items.OfType<DecorationItem>(), line => AssertColor(expected, line.Color));
            TextRunItem after = list.Items.OfType<TextRunItem>().Single(run => run.Text == "after");
            Assert.Equal(new DisplayColor(0, 0, 0, 1), after.Color);
            Assert.Equal(LayoutIssueKind.BackgroundClipText, Assert.Single(layout.Issues).Kind);
        }
    }

    [Fact]
    public void Only_the_layers_clipped_to_text_are_left_out()
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=d style='color:transparent;background:linear-gradient(red, red), linear-gradient(blue, blue) lime;"
                + "background-clip:text, padding-box'>x</div><div style='background-clip:text'>y</div>"
        );
        DisplayList list = layout.Paint();
        Assert.Equal(new DisplayColor(0, 0, 1, 1), Paint.Single<GradientItem>(list, "d").Gradient.ColorAt(0));
        Assert.Equal(new DisplayColor(0, 1, 0, 1), Paint.Single<FillItem>(list, "d").Color);
        Assert.Equal(Red, Paint.Single<TextRunItem>(list, "d").Color);
        Assert.Equal(1, Assert.Single(layout.Issues).Count);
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
}
