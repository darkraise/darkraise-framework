using System.Numerics;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class PaintingOrderTests
{
    [Fact]
    public void A_stacking_context_paints_in_appendix_e_order()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=top style='position:absolute;z-index:2;background:black;width:5px;height:5px'></div>
            <div id=neg style='position:absolute;z-index:-1;background:red;width:10px;height:10px'></div>
            <div id=block style='background:green;height:20px'>text<span id=inl style='background:blue'>x</span></div>
            <div id=pos style='position:relative;background:yellow;height:10px'></div>
            <div id=late style='background:gray;height:10px'></div>
            </body>
            """
        );
        Paint.AssertBalanced(list);
        string?[] fills = [.. list.Items.OfType<FillItem>().Select(Paint.Id)];
        Assert.Equal([null, "neg", "block", "late", "inl", "pos", "top"], fills);
        int text = Paint.IndexOf(list, list.Items.OfType<TextRunItem>().First(run => run.Text == "text"));
        Assert.InRange(
            text,
            Paint.IndexOf(list, Paint.Single<FillItem>(list, "late")),
            Paint.IndexOf(list, Paint.Single<FillItem>(list, "inl"))
        );
    }

    [Fact]
    public void Z_index_orders_layers_and_ties_keep_tree_order()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=a style='position:relative;z-index:3;background:red;height:5px'></div>
            <div id=b style='position:relative;z-index:1;background:red;height:5px'></div>
            <div id=c style='position:relative;z-index:1;background:red;height:5px'></div>
            <div id=d style='position:relative;z-index:-2;background:red;height:5px'></div>
            <div id=e style='position:relative;z-index:-5;background:red;height:5px'></div>
            </body>
            """
        );
        Assert.Equal(["e", "d", "b", "c", "a"], list.Items.OfType<FillItem>().Skip(1).Select(Paint.Id));
    }

    [Fact]
    public void Positioned_descendants_of_an_auto_layer_join_the_enclosing_stacking_context()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=p style='position:relative;background:red;height:20px'>
              <div id=inner style='position:relative;z-index:5;background:blue;height:5px'></div>
            </div>
            <div id=later style='position:relative;z-index:1;background:green;height:5px'></div>
            </body>
            """
        );
        // #inner (z 5) belongs to the root context, so #later (z 1) is under it.
        Assert.Equal(["p", "later", "inner"], list.Items.OfType<FillItem>().Skip(1).Select(Paint.Id));
    }

    [Fact]
    public void Opacity_groups_the_box_with_its_descendants()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=o style='opacity:0.5;background:red'><p id=c style='background:blue'>a</p></div></body>"
        );
        Paint.AssertBalanced(list);
        PushOpacityItem group = Paint.Single<PushOpacityItem>(list, "o");
        Assert.Equal(0.5f, group.Opacity);
        Assert.Contains(group, Paint.Enclosing(list, Paint.Single<FillItem>(list, "o")));
        Assert.Contains(group, Paint.Enclosing(list, Paint.Single<FillItem>(list, "c")));
        Assert.Contains(group, Paint.Enclosing(list, list.Items.OfType<TextRunItem>().Single()));
    }

    // The anonymous block around the text after a block shares the box's style object, not its effects.
    [Fact]
    public void Anonymous_blocks_do_not_repeat_their_parents_opacity_or_position()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=o style='opacity:0.5;position:relative;z-index:1;overflow:clip'><p>a</p>b</div></body>"
        );
        Paint.AssertBalanced(list);
        Assert.Single(list.Items.OfType<PushOpacityItem>());
        Assert.All(list.Items.OfType<PushClipItem>(), clip => Assert.Equal("o", Paint.Id(clip)));
    }

    [Fact]
    public void A_transform_rotates_about_its_origin()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=t style='width:100px;height:50px;transform:rotate(90deg);background:red'></div></body>"
        );
        Matrix3x2 m = Paint.Single<PushTransformItem>(list, "t").Transform;
        Vector2 corner = Vector2.Transform(Vector2.Zero, m);
        Assert.Equal(75, corner.X, 0.001f);
        Assert.Equal(-25, corner.Y, 0.001f);
        Assert.Contains(Paint.Single<PushTransformItem>(list, "t"), Paint.Enclosing(list, Paint.Single<FillItem>(list, "t")));
    }

    [Fact]
    public void Translate_rotate_and_scale_properties_apply_before_the_transform_list()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=t style='width:100px;height:50px;translate:10px 20px;transform:scale(2)'></div></body>"
        );
        Matrix3x2 m = Paint.Single<PushTransformItem>(list, "t").Transform;
        Vector2 corner = Vector2.Transform(Vector2.Zero, m);
        Assert.Equal(-40, corner.X, 0.001f);
        Assert.Equal(-5, corner.Y, 0.001f);

        (_, list) = Paint.Load(
            "<body style='margin:0'><div id=t style='width:100px;height:50px;transform:translateX(50%) skewX(45deg);transform-origin:0 0'></div></body>"
        );
        Vector2 point = Vector2.Transform(new Vector2(0, 10), Paint.Single<PushTransformItem>(list, "t").Transform);
        Assert.Equal(60, point.X, 0.001f);
        Assert.Equal(10, point.Y, 0.001f);
    }

    [Fact]
    public void Clip_path_inset_clips_the_box_and_its_content()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=c style='width:100px;height:50px;clip-path:inset(10px 20px round 5px);background:red'></div></body>"
        );
        PushClipItem clip = list.Items.OfType<PushClipItem>().First(c => Paint.Id(c) == "c");
        Assert.Equal(new DisplayRect(20, 10, 60, 30), clip.Bounds);
        Assert.Equal(new CornerRadius(5, 5), clip.Radii.TopLeft);
        Assert.Contains(clip, Paint.Enclosing(list, Paint.Single<FillItem>(list, "c")));
    }

    [Theory]
    [InlineData("circle()", 25, 0, 50, 50, 25, 25)]
    [InlineData("circle(10px at 20px 50%)", 10, 15, 20, 20, 10, 10)]
    [InlineData("circle(farthest-side at 0 0)", -100, -100, 200, 200, 100, 100)]
    [InlineData("ellipse(10% 20px at right 30px top 20px)", 60, 0, 20, 40, 10, 20)]
    [InlineData("ellipse()", 0, 0, 100, 50, 50, 25)]
    [InlineData("rect(5px 90px auto 10% round 4px)", 10, 5, 80, 45, 4, 4)]
    [InlineData("xywh(10px 5px 50% 20px)", 10, 5, 50, 20, 0, 0)]
    public void A_round_clip_path_is_a_rounded_rectangle(
        string shape,
        float x,
        float y,
        float width,
        float height,
        float rx,
        float ry
    )
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><div id=c style='width:100px;height:50px;clip-path:{shape};background:red'></div></body>"
        );
        PushClipItem clip = Paint.Single<PushClipItem>(list, "c");
        Assert.Null(clip.Shape);
        Assert.Equal(new DisplayRect(x, y, width, height), clip.Bounds);
        Assert.Equal(new CornerRadius(rx, ry), clip.Radii.BottomRight);
    }

    // A length can be longer than a float holds.
    [Theory]
    [InlineData("polygon(1e39px 0, 1e39px 9px, 0 1e39px)")]
    [InlineData("path('M1e39 0L1e39 1e39z')")]
    [InlineData("polygon(5px 5px)")]
    [InlineData("circle(0)")]
    public void A_clip_path_without_an_area_shows_nothing(string shape)
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><div id=p style=\"width:100px;height:100px;clip-path:{shape};background:red\"></div></body>"
        );
        PushClipItem clip = Paint.Single<PushClipItem>(list, "p");
        Assert.True(float.IsFinite(clip.Bounds.Right) && float.IsFinite(clip.Bounds.Bottom));
        Assert.DoesNotContain(clip.Shape?.Outlines ?? [], outline => outline.Count == 0);
        Assert.Equal("body", list.HitTest(40, 40)?.LocalName);
    }

    [Fact]
    public void A_polygon_and_a_path_clip_what_is_drawn_and_what_is_hit()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=p style='width:100px;height:100px;clip-path:polygon(0 0,100% 0,0 100%);background:red'></div>"
                + "<div id=e style='width:100px;height:100px;padding:10px;background:red;"
                + "clip-path:path(evenodd,\"M0 0h100v100h-100zM20 20h60v60h-60z\") content-box'></div></body>"
        );
        DisplayShape triangle = Paint.Single<PushClipItem>(list, "p").Shape!;
        Assert.Equal([new Vector2(0, 0), new Vector2(100, 0), new Vector2(0, 100)], triangle.Outlines.Single());
        Assert.False(triangle.IsEvenOdd);
        Assert.Equal("p", list.HitTest(40, 40)?.Id);
        Assert.Equal("body", list.HitTest(60, 60)?.LocalName);

        PushClipItem frame = Paint.Single<PushClipItem>(list, "e");
        Assert.True(frame.Shape!.IsEvenOdd);
        Assert.Equal(new DisplayRect(10, 110, 100, 100), frame.Bounds);
        Assert.Equal(2, frame.Shape.Outlines.Count);
        Assert.Equal("e", list.HitTest(20, 120)?.Id);
        Assert.Equal("body", list.HitTest(60, 160)?.LocalName);
    }

    [Fact]
    public void A_scroll_container_clips_its_content_and_reports_its_offsets()
    {
        (HtmlDocument document, Darkraise.Layout.DocumentLayout layout) = WebUnitLayout.Load(
            """
            <body style='margin:0'>
            <div id=s style='position:static;overflow:auto;width:100px;height:50px;border:5px solid black'>
              <div id=in style='height:200px;background:red'></div>
              <div id=rel style='position:relative;height:10px;background:blue'></div>
              <div id=abs style='position:absolute;top:0;left:0;width:10px;height:10px;background:green'></div>
            </div>
            </body>
            """
        );
        layout.ScrollTo(document.GetElementById("s"), 0, 30);
        DisplayList list = layout.Paint();
        Paint.AssertBalanced(list);
        // The container's clip opens once for its blocks' backgrounds, once for its content and once for its layer.
        PushScrollItem scroll = list.Items.OfType<PushScrollItem>().First(s => Paint.Id(s) == "s");
        Assert.Equal(new DisplayRect(5, 5, 100, 50), scroll.Viewport);
        Assert.Equal(30, scroll.ScrollY);
        Assert.Equal(210, scroll.ScrollHeight);
        FillItem inner = Paint.Single<FillItem>(list, "in");
        Assert.Equal(5 - 30, inner.Bounds.Y);
        Assert.Contains(Paint.Enclosing(list, inner), g => g is PushScrollItem && Paint.Id(g) == "s");
        Assert.Contains(
            list.Items.OfType<PushScrollItem>(),
            g => Paint.Enclosing(list, Paint.Single<FillItem>(list, "rel")).Contains(g)
        );
        // The absolute box's containing block is the initial one, outside the scroll container.
        Assert.DoesNotContain(
            Paint.Enclosing(list, Paint.Single<FillItem>(list, "abs")),
            g => g is PushScrollItem or PushClipItem
        );
    }

    [Fact]
    public void Overflow_clip_clips_only_its_axis_and_fixed_boxes_escape_clips()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=c style='overflow-x:clip;width:100px;height:50px;position:relative'>
              <div id=wide style='width:300px;height:100px;background:red'></div>
              <div id=f style='position:fixed;top:0;width:10px;height:10px;background:blue'></div>
            </div>
            </body>
            """
        );
        PushClipItem clip = list.Items.OfType<PushClipItem>().First(c => Paint.Id(c) == "c");
        Assert.Equal(0, clip.Bounds.X);
        Assert.Equal(100, clip.Bounds.Width);
        Assert.True(clip.Bounds.Y < -1000 && clip.Bounds.Bottom > 1000);
        Assert.Contains(Paint.Enclosing(list, Paint.Single<FillItem>(list, "wide")), g => Paint.Id(g) == "c");
        Assert.DoesNotContain(Paint.Enclosing(list, Paint.Single<FillItem>(list, "f")), g => Paint.Id(g) == "c");
    }

    [Fact]
    public void Outlines_come_after_the_content_of_their_stacking_context()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=o style='outline:2px solid blue;outline-offset:3px;width:10px;height:10px'></div>
            <div id=n style='background:red;height:10px'></div>
            </body>
            """
        );
        BorderItem outline = Assert.Single(list.Items.OfType<BorderItem>(), b => b.IsOutline);
        Assert.Equal("o", Paint.Id(outline));
        Assert.Equal(new DisplayRect(-5, -5, 20, 20), outline.Bounds);
        Assert.True(Paint.IndexOf(list, outline) > Paint.IndexOf(list, Paint.Single<FillItem>(list, "n")));
    }

    [Fact]
    public void Visibility_hidden_paints_nothing_of_the_box_but_a_visible_child()
    {
        (_, DisplayList list) = Paint.Load(
            "<div id=h style='visibility:hidden;background:red'>a<div id=v style='visibility:visible;background:blue'>b</div></div>"
        );
        Assert.DoesNotContain(list.Items, item => Paint.Id(item) == "h");
        Assert.Single(list.Items.OfType<FillItem>(), f => Paint.Id(f) == "v");
        Assert.Equal("b", Assert.Single(list.Items.OfType<TextRunItem>()).Text);
    }

    // Chrome hits and shows the upper item: an item paints as an inline block does (CSS Flexbox 1 §4.3).
    [Theory]
    [InlineData("display:grid", "grid-area:1/1")]
    [InlineData("display:flex", "width:100px;flex:none;margin-right:-100px")]
    public void Overlapping_items_paint_one_after_the_other(string container, string item)
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><div style='{container}'><div id=a style='{item};background:red'>lower</div>"
                + $"<div id=b style='{item};background:blue;height:50px'></div></div></body>"
        );
        Assert.True(
            Paint.IndexOf(list, Paint.Single<TextRunItem>(list, "a")) < Paint.IndexOf(list, Paint.Single<FillItem>(list, "b"))
        );
        Assert.Equal("b", list.HitTest(5, 5)?.Id);
    }

    [Fact]
    public void Clip_path_on_an_inline_box_clips_to_its_fragments()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><p style='margin:0'>ab<span id=c style='clip-path:inset(0 16px 0 0)'>text</span></p></body>"
        );
        PushClipItem clip = list.Items.OfType<PushClipItem>().First(c => Paint.Id(c) == "c");
        Assert.Equal(32, clip.Bounds.X, 0.1f);
        Assert.Equal(48, clip.Bounds.Width, 0.1f);
        Assert.Equal("c", list.HitTest(40, 8)?.Id);
        Assert.NotEqual("c", list.HitTest(90, 8)?.Id);
    }

    // A transformed box contains its fixed descendants, so its overflow clips them.
    [Fact]
    public void A_fixed_box_in_a_transformed_scroller_is_clipped_by_it()
    {
        (_, DisplayList list) = Paint.Load(
            "<div id=s style='width:50px;height:50px;overflow:hidden;transform:translate(0)'>"
                + "<div id=f style='position:fixed;left:40px;width:20px;height:20px;background:red'></div></div>"
        );
        Assert.Contains(
            Paint.Enclosing(list, Paint.Single<FillItem>(list, "f")),
            group => group is PushScrollItem && Paint.Id(group) == "s"
        );
    }
}
