using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

// D6: a tree as deep as the layout depth limit paints and hit-tests on a 512 KiB stack in Debug.
[Trait("Category", "Webview")]
public sealed class PaintDeepNestingTests
{
    public static TheoryData<string> Shapes =>
        new()
        {
            "div",
            "span",
            "span style='display:inline-block'",
            "div style='opacity:0.9'",
            "div style='overflow:hidden'|div style='position:relative;z-index:1'",
            "div style='transform:translateX(1px)'|span style='background:red'|div style='position:absolute;outline:1px solid'",
        };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_tree_at_the_depth_limit_paints_on_a_512_KiB_stack(string shape)
    {
        string html = DeepNestingTests.Nested(shape, LayoutLimits.MaxTreeDepth);
        (HtmlDocument document, DisplayList list, HtmlElement? hit) = DeepNestingTests.OnSmallStack(() =>
        {
            (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html);
            DisplayList list = layout.Paint();
            return (document, list, list.HitTest(10, 10));
        });
        Paint.AssertBalanced(list);
        Assert.Contains(
            list.Items,
            item => item is TextRunItem && ReferenceEquals(item.Element, document.GetElementById($"e{LayoutLimits.MaxTreeDepth}"))
        );
        Assert.NotNull(hit);
    }

    // Code that ran often is compiled anew, more than once, and its frames are larger with the methods made part of it.
    [Theory]
    [MemberData(nameof(Shapes))]
    public void It_does_so_as_the_code_runs_more_often(string shape)
    {
        string html = DeepNestingTests.Nested(shape, 40);
        for (int round = 0; round < 4; round++)
        {
            for (int i = 0; i < 1 << (2 * round); i++)
                WebUnitLayout.Load(html).Item2.Paint();
            // It is compiled in the background, a tenth of a second after it was called often enough.
            Thread.Sleep(120);
            A_tree_at_the_depth_limit_paints_on_a_512_KiB_stack(shape);
        }
    }
}
