using Darkraise.Layout;
using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

// The pictures filter, mix-blend-mode, mask and backdrop-filter paint into. Colours and stacking are Chrome 150's.
[Trait("Category", "Webview")]
public sealed class LayerTests
{
    private static DisplayList Load(string body, string css = "", ImageSize? background = null) =>
        Paint
            .Load($"<style>body {{ margin: 0 }} div {{ width: 100px; height: 50px }} {css}</style>{body}", background: background)
            .List;

    private static PushLayerItem Layer(string style) =>
        Paint.Single<PushLayerItem>(Load($"<div id=g style='background: red; {style}'></div>"), "g");

    // The pixels a box of rgb(200, 100, 50) has in Chrome after the filter.
    [Theory]
    [InlineData("brightness(.5)", 100, 50, 25)]
    [InlineData("brightness(1.5)", 255, 150, 75)]
    [InlineData("contrast(.5)", 164, 114, 89)]
    [InlineData("contrast(2)", 255, 73, 0)]
    [InlineData("grayscale(1)", 118, 118, 118)]
    [InlineData("grayscale(.5)", 159, 109, 84)]
    [InlineData("sepia(1)", 165, 147, 114)]
    [InlineData("sepia(.4)", 186, 119, 76)]
    [InlineData("saturate(.3)", 142, 112, 97)]
    [InlineData("saturate(2)", 255, 82, 0)]
    [InlineData("hue-rotate(90deg)", 50, 146, 35)]
    [InlineData("hue-rotate(200deg)", 64, 125, 209)]
    [InlineData("invert(1)", 55, 155, 205)]
    [InlineData("invert(.25)", 164, 114, 89)]
    [InlineData("contrast(calc(-1))", 128, 128, 128)]
    [InlineData("brightness(2) brightness(.5)", 128, 100, 50)]
    public void Colour_functions_give_chromes_colours(string filter, int red, int green, int blue)
    {
        float[] colour = [200 / 255f, 100 / 255f, 50 / 255f, 1];
        foreach (DisplayFilter function in Layer($"filter: {filter}").Filters)
        {
            Assert.Equal(DisplayFilterKind.ColorMatrix, function.Kind);
            IReadOnlyList<float> m = function.Matrix;
            float[] before = colour;
            colour =
            [
                .. Enumerable
                    .Range(0, 4)
                    .Select(row =>
                        Math.Clamp(Enumerable.Range(0, 4).Sum(i => m[row * 5 + i] * before[i]) + m[row * 5 + 4], 0, 1)
                    ),
            ];
        }
        Assert.Equal(1, colour[3]);
        Assert.InRange(colour[0] * 255, red - 1.5f, red + 1.5f);
        Assert.InRange(colour[1] * 255, green - 1.5f, green + 1.5f);
        Assert.InRange(colour[2] * 255, blue - 1.5f, blue + 1.5f);
    }

    [Fact]
    public void An_opacity_function_scales_the_alpha()
    {
        DisplayFilter function = Assert.Single(Layer("filter: opacity(25%)").Filters);
        Assert.Equal(0.25f, function.Matrix[18]);
    }

    [Fact]
    public void Blurs_take_their_length_as_the_deviation()
    {
        PushLayerItem layer = Layer("filter: blur(4px) drop-shadow(3px -2px 5px rgb(0 0 255 / .5))");
        Assert.Equal(
            [(DisplayFilterKind.Blur, 4f, 0f, 0f), (DisplayFilterKind.DropShadow, 5f, 3f, -2f)],
            layer.Filters.Select(f => (f.Kind, f.Deviation, f.OffsetX, f.OffsetY))
        );
        Assert.Equal(
            new DisplayColor(0, 0, 1, 0.5f),
            layer.Filters[1].Color with
            {
                A = MathF.Round(layer.Filters[1].Color.A, 2),
            }
        );
    }

    [Theory]
    [InlineData("filter: none")]
    [InlineData("filter: blur(0)")]
    [InlineData("filter: brightness(1) grayscale(0)")]
    [InlineData("mix-blend-mode: normal")]
    [InlineData("isolation: isolate")]
    [InlineData("mask-image: none")]
    [InlineData("mask-image: none, none")]
    public void An_effect_that_changes_nothing_asks_for_no_picture(string style) =>
        Assert.Empty(Load($"<div id=g style='background: red; {style}'></div>").Items.OfType<PushLayerItem>());

    [Fact]
    public void Filters_are_limited_in_number_and_reach()
    {
        PushLayerItem many = Layer("filter:" + string.Concat(Enumerable.Repeat(" invert(1)", 200)));
        Assert.Equal(64, many.Filters.Count);
        PushLayerItem wide = Layer("filter: blur(300px) blur(9999px) blur(9999px)");
        Assert.InRange(wide.Filters.Sum(f => f.Deviation), 341, 342);
    }

    [Fact]
    public void A_layer_covers_what_its_items_do()
    {
        DisplayList list = Load(
            """
            <div style="height: 0"></div>
            <div id=g style="position: absolute; left: 10px; top: 20px; filter: blur(2px)">
              <div style="position: absolute; left: 200px; top: 5px; background: red; transform: translate(10px, 0)"></div>
              <div style="overflow: hidden; background: blue"><div style="background: red; width: 9999px"></div></div>
              <div id=in style="position: absolute; left: 0; top: 100px; filter: drop-shadow(0 40px 0 red); background: red"></div>
            </div>
            """
        );
        PushLayerItem layer = Paint.Single<PushLayerItem>(list, "g");
        // Each box may be drawn a pixel larger.
        Assert.Equal(new DisplayRect(9, 19, 312, 142 + 50), layer.Bounds);
        Assert.Equal(new DisplayRect(9, 119, 102, 52), Paint.Single<PushLayerItem>(list, "in").Bounds);
        Paint.AssertBalanced(list);
    }

    [Fact]
    public void Text_is_covered_with_its_shadow()
    {
        DisplayList list = Load("<div id=g style='filter: blur(1px); text-shadow: 300px 0 red'>X</div>");
        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());
        DisplayRect bounds = Paint.Single<PushLayerItem>(list, "g").Bounds;
        Assert.True(bounds.X < run.X && bounds.Y < run.Baseline - 16 && bounds.Bottom > run.Baseline);
        Assert.True(bounds.Right > run.X + run.Width + 300);
    }

    // Chrome lets a box blend with what lies under a parent that is no stacking context, and not past one that is.
    [Fact]
    public void A_blended_box_stays_inside_its_stacking_context()
    {
        const string blended = "<div class=b style='background: red; mix-blend-mode: multiply'></div>";
        DisplayList open = Load($"<div id=g style='position: absolute'>{blended}</div>");
        PushLayerItem layer = Assert.Single(open.Items.OfType<PushLayerItem>());
        Assert.Equal(DisplayBlend.Multiply, layer.Blend);

        DisplayList closed = Load($"<div id=g style='position: absolute; z-index: 1'>{blended}</div>");
        PushLayerItem[] layers = [.. closed.Items.OfType<PushLayerItem>()];
        Assert.Equal([true, false], layers.Select(item => item is { IsReadInside: true, Blend: DisplayBlend.Normal }));
        Assert.Equal("g", Paint.Id(layers[0]));
        Assert.Equal([layers[0]], Paint.Enclosing(closed, layers[1]));
    }

    [Theory]
    [InlineData("filter: blur(1px)", true)]
    [InlineData("backdrop-filter: blur(1px)", true)]
    [InlineData("mix-blend-mode: multiply", false)]
    [InlineData("isolation: isolate", false)]
    [InlineData("mask-image: linear-gradient(red, red)", false)]
    public void A_filtered_box_holds_its_fixed_descendants(string style, bool holds)
    {
        DisplayList list = Load(
            $"<div style='margin: 30px 0 0 40px; {style}'><div id=f style='position: fixed; left: 5px; top: 5px; background: red'></div></div>"
        );
        Assert.Equal(
            holds ? (45f, 35f) : (5f, 5f),
            (Paint.Single<FillItem>(list, "f").Bounds.X, Paint.Single<FillItem>(list, "f").Bounds.Y)
        );
    }

    // In Chrome the root's filter leaves a fixed box where it is on the screen.
    [Theory]
    [InlineData("html", "filter: invert(1)", false)]
    [InlineData("html", "backdrop-filter: blur(1px)", false)]
    [InlineData("html", "transform: translate(0)", true)]
    [InlineData("body", "filter: invert(1)", true)]
    public void The_roots_filter_leaves_fixed_boxes_to_the_viewport(string element, string style, bool holds)
    {
        DisplayList list = Load(
            "<p style='height: 3000px; margin: 0'></p><div id=f style='position: fixed; bottom: 0; background: red'></div>",
            $"{element} {{ {style} }}"
        );
        Assert.Equal(holds ? 2950 : 750, Paint.Single<FillItem>(list, "f").Bounds.Y);
    }

    [Theory]
    [InlineData("filter: blur(1px)", "fixed", true)]
    [InlineData("backdrop-filter: blur(1px)", "absolute", true)]
    [InlineData("transform: scale(2)", "fixed", false)]
    public void A_filtered_inline_box_holds_what_is_out_of_the_flow(string style, string position, bool holds)
    {
        DisplayList list = Load(
            $"<div style='margin: 30px 0 0 40px; width: 400px'><span style='{style}'>x<b id=f style='position: {position}; left: 0; top: 0; "
                + "width: 5px; height: 5px; background: red'></b></span></div>"
        );
        Assert.Equal(holds ? 40 : 0, Paint.Single<FillItem>(list, "f").Bounds.X);
    }

    [Theory]
    [InlineData("filter: blur(1px)")]
    [InlineData("backdrop-filter: blur(1px)")]
    [InlineData("mix-blend-mode: multiply")]
    [InlineData("isolation: isolate")]
    [InlineData("mask: linear-gradient(red, red)")]
    public void An_effect_makes_a_stacking_context(string style)
    {
        DisplayList list = Load(
            $"<div style='{style}'><div id=high style='position: relative; z-index: 9; background: red'></div></div>"
                + "<div id=later style='position: relative; margin-top: -50px; background: blue'></div>"
        );
        Assert.True(
            Paint.IndexOf(list, Paint.Single<FillItem>(list, "high")) < Paint.IndexOf(list, Paint.Single<FillItem>(list, "later"))
        );
    }

    [Fact]
    public void A_masks_layers_are_placed_as_backgrounds_are()
    {
        DisplayList list = Load(
            "<div id=g style='box-sizing: border-box; padding: 5px; background: red; border: 1px solid; "
                + "mask: linear-gradient(#000 0 0) content-box exclude, url(a.png) right bottom / 20px no-repeat, none'></div>",
            background: new ImageSize(40, 20)
        );
        PushLayerItem layer = Paint.Single<PushLayerItem>(list, "g");
        Assert.Equal([MaskComposite.Exclude, MaskComposite.Add, MaskComposite.Add], layer.Mask.Select(mask => mask.Composite));
        Assert.Equal(new DisplayRect(6, 6, 88, 38), Assert.IsType<GradientItem>(layer.Mask[0].Image).Bounds);
        Assert.Equal(new DisplayRect(80, 40, 20, 10), Assert.IsType<ImageItem>(layer.Mask[1].Image).Destination);
        Assert.Null(layer.Mask[2].Image);
        Assert.Equal(list.Items.Count(item => item is GradientItem or ImageItem), 0);
    }

    // As in Chrome, a mask whose picture has not loaded hides the box.
    [Fact]
    public void A_mask_without_its_picture_is_transparent()
    {
        MaskLayer mask = Assert.Single(Layer("mask-image: url(missing.png)").Mask);
        Assert.Null(mask.Image);
    }

    [Fact]
    public void A_backdrop_filter_keeps_the_box_it_shows_in()
    {
        PushLayerItem layer = Layer("backdrop-filter: blur(8px) saturate(180%); border-radius: 6px; opacity: .5");
        Assert.Empty(layer.Filters);
        Assert.Equal(2, layer.BackdropFilters.Count);
        Assert.Equal(new DisplayRect(0, 0, 100, 50), layer.BackdropBounds);
        Assert.Equal(new CornerRadius(6, 6), layer.BackdropRadii.TopLeft);
        Assert.Equal(0.5f, layer.Opacity);
    }

    [Fact]
    public void An_opacity_around_a_backdrop_filter_is_a_picture()
    {
        const string glass = "<div style='position: relative; z-index: 1'><div style='backdrop-filter: blur(2px)'></div></div>";
        PushLayerItem layer = Paint.Single<PushLayerItem>(Load($"<div id=g style='opacity: .5'>{glass}</div>"), "g");
        Assert.Equal(0.5f, layer.Opacity);
        Assert.Single(Load("<div id=g style='opacity: .5; background: red'></div>").Items.OfType<PushOpacityItem>());
    }

    // Chrome filters the page's background with the root element, though not the white under it, and a body's background only
    // with the root it moved to.
    [Theory]
    [InlineData("html { background: red; filter: invert(1) }", true)]
    [InlineData("html { background: red; opacity: .5 }", true)]
    [InlineData("html { filter: invert(1) } body { background: red }", true)]
    [InlineData("body { background: red; filter: invert(1) }", false)]
    public void The_pages_background_goes_through_the_roots_effects(string css, bool inside)
    {
        DisplayList list = Load("<p>x</p>", css);
        FillItem[] fills = [.. list.Items.OfType<FillItem>()];
        Assert.Empty(Paint.Enclosing(list, fills[0]));
        Assert.Equal(inside ? 1 : 0, Paint.Enclosing(list, fills[1]).Count);
        Assert.Equal(new DisplayRect(0, 0, 1280, 800), fills[1].Bounds);
    }

    [Fact]
    public void A_point_hits_through_a_layer()
    {
        DisplayList list = Load("<div id=g style='filter: blur(1px); background: red'></div>");
        Assert.Equal("g", list.HitTest(10, 10)?.Id);
    }
}
