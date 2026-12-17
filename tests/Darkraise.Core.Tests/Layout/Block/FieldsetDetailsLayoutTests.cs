using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Block;

// Expected boxes from Chrome 150 with the box font (16px/20px), x, y, width, height, within a layout unit (1/64 px).
[Trait("Category", "Webview")]
public sealed class FieldsetDetailsLayoutTests
{
    private const string Sheet = "<style>*{font-size:16px;line-height:20px} body{margin:0}</style>";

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
