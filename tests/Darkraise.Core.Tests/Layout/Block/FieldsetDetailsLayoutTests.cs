using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Block;

// Expected boxes from Chrome 150 with the box font (16px/20px), x, y, width, height, within a layout unit (1/64 px).
[Trait("Category", "Webview")]
public sealed class FieldsetDetailsLayoutTests
{
    private const string Sheet = "<!doctype html><style>*{font-size:16px;line-height:20px} body{margin:0}</style>";

    // A fieldset's first legend sits in its block-start border, shrink-to-fit: the border is centred on it when the
    // legend is taller, and it is centred in the border otherwise; the legend's top margin is dropped.
    [Fact]
    public void A_rendered_legend_sits_in_the_block_start_border()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Sheet
                + "<fieldset id=f1 style='margin:0;padding:10px;border:2px solid'><legend id=l1 style='padding:0'>Title</legend>"
                + "<div id=d1 style='height:30px'></div></fieldset>"
                + "<fieldset id=f2 style='margin:0;padding:10px;border:40px solid'><legend id=l2 style='padding:0'>Ti</legend>"
                + "<div id=d2 style='height:30px'></div></fieldset>"
                + "<fieldset id=f3 style='margin:0;padding:0;border:0'><legend id=l3 style='margin:4px 6px;padding:0 3px'>Abc</legend>"
                + "<div id=d3 style='height:10px'></div></fieldset>"
        );
        AssertBox(document, layout, "f1", 0, 0, 1280, 72);
        AssertBox(document, layout, "l1", 12, 0, 80.015625f, 20);
        AssertBox(document, layout, "d1", 12, 30, 1256, 30);
        AssertBox(document, layout, "f2", 0, 72, 1280, 130);
        AssertBox(document, layout, "l2", 50, 82, 32.015625f, 20);
        AssertBox(document, layout, "d2", 50, 122, 1180, 30);
        AssertBox(document, layout, "f3", 0, 202, 1280, 34);
        AssertBox(document, layout, "l3", 6, 202, 54.015625f, 20);
        AssertBox(document, layout, "d3", 0, 226, 1280, 10);
    }

    // The space a legend taller than the border takes comes out of a height the fieldset is given: its own, a stretched
    // or flexed one, and one an absolute position gives.
    [Fact]
    public void A_given_height_includes_the_legends_space()
    {
        const string fieldset = "style='margin:0;border:2px solid;padding:5px;";
        const string content = "'><legend style='padding:0'>l</legend><div style='height:30px'></div></fieldset>";
        const string tall = "<div style='height:120px;width:20px'></div></div>";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Sheet
                + $"<div style='display:grid'><fieldset id=grid {fieldset}{content}</div>"
                + $"<div style='display:grid;grid-template-columns:200px 50px'><fieldset id=tall {fieldset}{content}{tall}"
                + $"<div style='display:flex'><fieldset id=row {fieldset}{content}{tall}"
                + $"<div style='display:flex;flex-direction:column'><fieldset id=column {fieldset}{content}</div>"
                + $"<div style='display:flex;flex-direction:column;height:150px'><fieldset id=grown {fieldset}flex:1{content}</div>"
                + $"<fieldset id=content {fieldset}height:100px{content}"
                + $"<fieldset id=border {fieldset}height:100px;box-sizing:border-box{content}"
                + $"<fieldset id=least {fieldset}min-height:100px{content}"
                + $"<fieldset id=most {fieldset}max-height:20px{content}"
                + $"<fieldset id=small {fieldset}height:10px{content}"
                + $"<div style='display:grid'><fieldset id=gridleast {fieldset}min-height:100px{content}</div>"
                + $"<div style='display:grid'><fieldset id=gridborder {fieldset}min-height:100px;box-sizing:border-box{content}</div>"
                + $"<div style='position:relative;height:100px'><fieldset id=inset {fieldset}position:absolute;top:0;bottom:0{content}</div>"
        );
        (string Id, float Height)[] expected =
        [
            ("grid", 62),
            ("tall", 120),
            ("row", 120),
            ("column", 62),
            ("grown", 150),
            ("content", 114),
            ("border", 100),
            ("least", 114),
            ("most", 34),
            ("small", 32),
            ("gridleast", 114),
            ("gridborder", 100),
            ("inset", 100),
        ];
        Assert.Equal(expected, expected.Select(e => (e.Id, layout.BorderBox(document.GetElementById(e.Id)!)!.Value.Height)));
    }

    // A percentage inside resolves against what the legend leaves of the height.
    [Fact]
    public void A_percentage_height_in_a_fieldset_leaves_the_legends_space()
    {
        const string rest = "border:2px solid;padding:5px'><legend style='padding:0'>l</legend><div id=";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Sheet
                + $"<fieldset style='margin:0;height:100px;{rest}own style='height:100%'></div></fieldset>"
                + $"<div style='display:grid;grid-template-columns:200px 50px'><fieldset style='margin:0;{rest}stretched style='height:100%'></div></fieldset>"
                + "<div style='height:120px'></div></div>"
        );
        Assert.Equal(82, layout.BorderBox(document.GetElementById("own")!)!.Value.Height);
        Assert.Equal(88, layout.BorderBox(document.GetElementById("stretched")!)!.Value.Height);
    }

    // A stretched item that already has its size is not laid out again, or the work doubles with each level.
    [Theory]
    [InlineData("display:grid")]
    [InlineData("display:inline-grid")]
    [InlineData("display:flex;flex-direction:column")]
    public void Nested_fieldsets_stay_within_the_layout_budget(string container)
    {
        var html = new System.Text.StringBuilder(Sheet);
        for (int level = 0; level < 40; level++)
            html.Append("<div style='").Append(container).Append("'><fieldset><legend>l</legend>");
        DocumentLayout layout = WebUnitLayout.LoadDocument(HtmlDocument.Parse(html.ToString()), maxBoxLayouts: 5_000);
        Assert.Empty(layout.Issues);
    }

    // A closed details element shows its first summary; the rest is laid out after it, in a formatting context of no
    // height, and still has boxes.
    [Fact]
    public void A_closed_details_element_holds_only_its_summary()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Sheet
                + "<details id=c1 style='border:1px solid;padding:5px'><summary id=s1>Sum</summary>"
                + "<p id=p1 style='height:40px;margin:10px'>x</p></details><div id=a1 style='height:5px'></div>"
                + "<details id=o1 open style='border:1px solid;padding:5px'><summary id=s2>Sum</summary>"
                + "<p id=p2 style='height:40px;margin:10px'>x</p></details><div id=a2 style='height:5px'></div>"
                + "<details id=c2 style='margin:0'>text<summary id=s3>S</summary>more</details><div id=a3 style='height:5px'></div>"
        );
        AssertBox(document, layout, "c1", 0, 0, 1280, 32);
        AssertBox(document, layout, "s1", 6, 6, 1268, 20);
        AssertBox(document, layout, "p1", 16, 36, 1248, 40);
        AssertBox(document, layout, "a1", 0, 32, 1280, 5);
        AssertBox(document, layout, "o1", 0, 37, 1280, 92);
        AssertBox(document, layout, "p2", 16, 73, 1248, 40);
        AssertBox(document, layout, "a2", 0, 129, 1280, 5);
        AssertBox(document, layout, "c2", 0, 134, 1280, 20);
        AssertBox(document, layout, "s3", 0, 134, 1280, 20);
        AssertBox(document, layout, "a3", 0, 154, 1280, 5);
    }

    // A fieldset is a formatting context: its content's margins stay inside it.
    [Fact]
    public void A_closed_details_element_that_is_a_table_shows_its_summary()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Sheet
                + "<details id=c style='display:table;border-spacing:0'><summary id=s style='height:20px'>Sum</summary>"
                + "<p id=p style='height:40px;margin:0'>x</p></details><div id=after style='height:5px'></div>"
        );
        Assert.Equal(20f, layout.BoxOf(document.GetElementById("c")!)!.Height);
        Assert.False(ParentOf(layout.Root!, layout.BoxOf(document.GetElementById("s")!)!)!.HidesContent);
        Assert.True(ParentOf(layout.Root!, layout.BoxOf(document.GetElementById("p")!)!)!.HidesContent);

        static LayoutBox? ParentOf(LayoutBox around, LayoutBox box) =>
            around.Children.Contains(box)
                ? around
                : around.Children.Select(child => ParentOf(child, box)).FirstOrDefault(found => found is not null);
    }

    [Fact]
    public void A_fieldset_holds_its_contents_margins()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Sheet
                + "<fieldset id=f style='margin:0;padding:0;border:0'><div id=d style='margin:20px 0;height:10px'></div></fieldset>"
                + "<div id=after style='height:5px'></div>"
        );
        AssertBox(document, layout, "f", 0, 0, 1280, 50);
        AssertBox(document, layout, "d", 0, 20, 1280, 10);
        AssertBox(document, layout, "after", 0, 50, 1280, 5);
    }

    // The legend is no item of a flex or grid fieldset, wherever it stands among the children: the items start below it.
    [Theory]
    [InlineData("flex", "", 12, 52, 26)]
    [InlineData("inline-flex", "", 12, 52, 26)]
    [InlineData("flex;max-height:14px", "", 12, 52, 26)]
    [InlineData("flex;flex-direction:column", "", 12, 12, 36)]
    [InlineData("grid", "", 12, 12, 36)]
    [InlineData("flex", "margin-left:auto", 340, 52, 26)]
    [InlineData("flex", "margin:0 auto", 176, 52, 26)]
    public void A_flex_or_grid_fieldset_seats_its_legend_in_the_border(
        string display,
        string legend,
        float legendX,
        float secondX,
        float secondY
    )
    {
        string rendered = $"<legend id=l style='padding:0;line-height:16px;{legend}'>Leg</legend>";
        const string first = "<div id=a style='height:10px;width:40px'></div>";
        const string second = "<div id=b style='height:10px;width:40px'></div>";
        foreach (string children in new[] { rendered + first + second, first + rendered + second })
        {
            (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
                Sheet
                    + $"<div style='width:400px'><fieldset style='margin:0;padding:10px;border:2px solid;display:{display}'>{children}</fieldset></div>"
            );
            AssertBox(document, layout, "l", legendX, 0, 48, 16);
            AssertBox(document, layout, "a", 12, 26, 40, 10);
            AssertBox(document, layout, "b", secondX, secondY, 40, 10);
        }
    }

    private static void AssertBox(HtmlDocument document, DocumentLayout layout, string id, float x, float y, float w, float h)
    {
        LayoutRect box = layout.BorderBox(document.GetElementById(id)!)!.Value;
        float[] expected = [x, y, w, h];
        float[] actual = [box.X, box.Y, box.Width, box.Height];
        for (int i = 0; i < 4; i++)
            Assert.True(
                Math.Abs(expected[i] - actual[i]) < 0.02f,
                $"{id}: [{string.Join(", ", actual)}], Chrome [{string.Join(", ", expected)}]"
            );
    }
}
