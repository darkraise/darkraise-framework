using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Flow;

/// <summary>Which box has which flow, and what floats make of it.</summary>
[Trait("Category", "Webview")]
public sealed class BoxFlowTests
{
    private static List<LayoutBox> Boxes(LayoutBox box) =>
        [box, .. box.Marker is { } marker ? Boxes(marker) : [], .. box.Children.SelectMany(Boxes)];

    private static List<LayoutBox> Boxes(string html) => Boxes(WebUnitLayout.Load(html).Layout.Root!);

    private static LayoutBox ById(List<LayoutBox> boxes, string id) => boxes.Single(box => box.Element?.Id == id);

    // The own and the outer flow, as "rtl in ltr".
    private static string FlowsOf(LayoutBox box) => $"{Name(box.Flow)} in {Name(box.OuterFlow)}";

    private static string Name(Darkraise.Css.StyleFlow flow) => flow.IsRightToLeft ? "rtl" : "ltr";

    [Fact]
    public void A_box_has_its_own_flow_and_that_of_the_container_around_it()
    {
        List<LayoutBox> boxes = Boxes(
            """
            <div id=a style="direction: rtl">text<p id=b style="direction: ltr"></p>
              <span id=c style="direction: ltr"><b id=d></b><div id=e></div></span></div><p id=f></p>
            """
        );

        Assert.Equal("rtl in ltr", FlowsOf(ById(boxes, "a")));
        Assert.Equal("ltr in rtl", FlowsOf(ById(boxes, "b")));
        Assert.Equal("ltr in rtl", FlowsOf(ById(boxes, "c")));
        Assert.Equal("ltr in rtl", FlowsOf(ById(boxes, "d")));
        Assert.Equal("ltr in rtl", FlowsOf(ById(boxes, "e")));
        Assert.Equal("ltr in ltr", FlowsOf(ById(boxes, "f")));
        Assert.All(ById(boxes, "a").Children.Where(box => box.IsAnonymous), box => Assert.Equal("rtl in rtl", FlowsOf(box)));
    }

    [Fact]
    public void A_cell_is_in_its_table_and_a_marker_in_its_item()
    {
        List<LayoutBox> boxes = Boxes(
            """
            <table id=t dir=rtl><tr id=r dir=ltr><td id=c></td></tr></table><ul><li id=i dir=rtl>x</li></ul>
            """
        );

        Assert.Equal("ltr in rtl", FlowsOf(ById(boxes, "r")));
        Assert.Equal("ltr in rtl", FlowsOf(ById(boxes, "c")));
        Assert.Equal("rtl in rtl", FlowsOf(ById(boxes, "i").Marker!));
    }

    [Theory]
    [InlineData("<body dir=rtl>x", "rtl in rtl", "rtl in rtl")]
    [InlineData("<html dir=rtl><body dir=ltr>x", "ltr in ltr", "ltr in ltr")]
    [InlineData("<html dir=rtl><body>x", "rtl in rtl", "rtl in rtl")]
    [InlineData("<html dir=rtl><body dir=ltr style='display: none'>x", "rtl in rtl", null)]
    [InlineData("<body dir=rtl style='display: contents'>x", "ltr in ltr", null)]
    [InlineData("<body dir=rtl style='container-type: inline-size'>x", "ltr in ltr", "rtl in ltr")]
    [InlineData("<html style='container-type: size'><body dir=rtl>x", "ltr in ltr", "rtl in ltr")]
    public void The_root_has_the_flow_of_the_body(string html, string root, string? body)
    {
        List<LayoutBox> boxes = Boxes(html);

        Assert.Equal(root, FlowsOf(boxes[0]));
        Assert.Equal(body, boxes.Find(box => box.Element?.LocalName == "body") is { } found ? FlowsOf(found) : null);
    }

    [Fact]
    public void An_anonymous_box_of_the_root_has_the_flow_of_the_root()
    {
        LayoutBox root = Boxes(
            "<style>html::before { content: 'a'; display: block }</style><body dir=rtl style='display: inline'>x"
        )[0];

        LayoutBox line = Assert.Single(root.Children, box => box.IsAnonymous);
        Assert.Equal("rtl in rtl", FlowsOf(line));
    }

    // 9 px and 3 px collapse beside the first cell, which is at the right: half of each width is the cell's own.
    [Fact]
    public void The_borders_of_a_table_that_is_the_root_lie_on_the_sides_of_the_body()
    {
        List<LayoutBox> boxes = Boxes(
            """
            <style>html { display: table; border-collapse: collapse } body { display: table-row }
            p { display: table-cell; width: 20px; padding: 0; border: 3px solid; border-left-width: 9px }</style>
            <body dir=rtl><p id=a></p><p id=b></p>
            """
        );

        Assert.Equal((9 / 2f, 3 / 2f), (ById(boxes, "a").Border.Left, ById(boxes, "a").Border.Right));
        Assert.Equal((9 / 2f, 9 / 2f), (ById(boxes, "b").Border.Left, ById(boxes, "b").Border.Right));
    }

    [Fact]
    public void The_computed_style_of_the_root_stays_its_own()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load("<body dir=rtl>x");

        Assert.Equal(document.DocumentElement, layout.Root!.Element);
        Assert.False(layout.Root.Style.Flow.IsRightToLeft);
        Assert.True(layout.Root.Flow.IsRightToLeft);
    }

    [Fact]
    public void Logical_floats_go_by_the_container()
    {
        List<LayoutBox> boxes = Boxes(
            """
            <style>.s { float: inline-start; clear: inline-end } .l { float: left; clear: both } div { width: 90px }</style>
            <div><i id=a class=s dir=rtl>x</i></div><div dir=rtl><i id=b class=s dir=ltr>x</i><i id=c class=l>x</i><i id=d>x</i></div>
            """
        );

        Assert.Equal((FloatSides.Left, FloatSides.Right), Sides("a"));
        Assert.Equal((FloatSides.Right, FloatSides.Left), Sides("b"));
        Assert.Equal((FloatSides.Left, FloatSides.Both), Sides("c"));
        Assert.Equal((FloatSides.None, FloatSides.None), Sides("d"));
        // The boxes themselves are placed by it.
        LayoutBox b = ById(boxes, "b");
        Assert.Equal(90, b.X + b.Width, 1);

        (FloatSides, FloatSides) Sides(string id) => (ById(boxes, id).FloatSide, ById(boxes, id).ClearedSides);
    }

    [Fact]
    public void The_fragments_of_an_inline_box_have_the_outer_edges_unless_it_says_otherwise()
    {
        LayoutBox box = ById(Boxes("<div style='width: 40px'><b id=a>one two three</b></div>"), "a");

        Assert.Null(box.FragmentSides);
        Assert.Equal(
            [BoxSides.Left, .. Enumerable.Repeat(BoxSides.None, box.Fragments!.Count - 2), BoxSides.Right],
            Enumerable.Range(0, box.Fragments.Count).Select(box.SidesOf)
        );

        box.FragmentSides = [.. box.Fragments.Select(_ => BoxSides.Both)];
        Assert.Equal(BoxSides.Both, box.SidesOf(1));
    }
}
