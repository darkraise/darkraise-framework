using System.Text;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

// D6: a tree as deep as WebLimits.MaxTreeDepth restyles and lays out on a 512 KiB stack (2 KiB a level), and content
// deeper is left out and reported.
[Trait("Category", "Webview")]
public sealed class DeepNestingTests
{
    // The same frames are larger on Windows, so the other systems keep some of the 512 KiB free for them.
    private static readonly int StackSize = (OperatingSystem.IsWindows() ? 512 : 432) * 1024;

    // The elements of one level of each shape, cycled from the body down.
    public static TheoryData<string> Shapes =>
        new()
        {
            "div",
            "span",
            "span style='display:inline-block'",
            "div style='position:relative'|div style='position:absolute;left:1px'",
            "ul|li",
            "div style='display:flex'",
            "div style='display:flex;flex-direction:column;align-items:center'",
            "span style='display:inline-flex'",
            "div style='display:flex;flex-flow:column wrap;height:90%'",
            "table|tbody|tr|td",
            "div style='float:left'",
            "div|div style='float:right'",
            "span|span style='float:left'",
            "div style='overflow:hidden;clear:left'|i style='float:left'",
            "div style='display:grid;grid-template-columns:1fr auto'",
            "div style='display:grid;grid-template-columns:repeat(auto-fill,minmax(10px,1fr));place-items:center'|span style='display:inline-grid'",
            "ruby|rt",
            "ruby|rt|div style='float:left'",
            "div|span|span style='display:inline-block'|div style='position:absolute'|p|li style='list-style-position:inside'",
        };

    internal static string Nested(string shape, int depth)
    {
        string[] levels = shape.Split('|');
        var html = new StringBuilder("<!DOCTYPE html><html><head></head><body>");
        var closes = new Stack<string>();
        // The root element is depth 1 and the body 2.
        for (int level = 3; level <= depth; level++)
        {
            string tag = levels[(level - 3) % levels.Length];
            html.Append('<').Append(tag).Append(" id=e").Append(level).Append(">x ");
            closes.Push(tag.Split(' ')[0]);
        }
        while (closes.Count > 0)
            html.Append("</").Append(closes.Pop()).Append('>');
        return html.Append("</body></html>").ToString();
    }

    internal static T OnSmallStack<T>(Func<T> work)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = work();
                }
                catch (Exception e)
                {
                    failure = e;
                }
            },
            StackSize
        );
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("Layout failed on the small stack.", failure);
        return result;
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_tree_at_the_depth_limit_lays_out_on_a_512_KiB_stack(string shape)
    {
        string html = Nested(shape, LayoutLimits.MaxTreeDepth);
        (HtmlDocument document, DocumentLayout layout) = OnSmallStack(() => WebUnitLayout.Load(html));
        Assert.NotNull(layout.BorderBox(document.GetElementById($"e{LayoutLimits.MaxTreeDepth}")!));
        Assert.Empty(layout.Issues);
    }

    // Each level brings up to three anonymous table parts with it.
    [Theory]
    [InlineData("span style='display:table-cell'")]
    [InlineData("div style='display:table-row'")]
    [InlineData("div style='display:table-row-group'")]
    [InlineData("div style='display:table'")]
    [InlineData("div style='display:table-caption'")]
    [InlineData("div style='display:table-row'|div style='display:table'")]
    public void Anonymous_table_parts_count_toward_the_depth_limit(string shape)
    {
        string html = Nested(shape, LayoutLimits.MaxTreeDepth);
        DocumentLayout layout = OnSmallStack(() => WebUnitLayout.Load(html).Item2);
        Assert.Equal(LayoutIssueKind.TreeDepth, Assert.Single(layout.Issues).Kind);
    }

    [Fact]
    public void Display_contents_elements_count_toward_the_depth_limit()
    {
        HtmlDocument document = HtmlDocument.Parse("<!DOCTYPE html><html><head></head><body></body></html>");
        HtmlElement parent = document.Body!;
        for (int level = 3; level <= LayoutLimits.MaxTreeDepth + 40; level++)
        {
            HtmlElement div = document.CreateElement("div");
            div.SetAttribute("style", "display: contents");
            parent.AppendChild(div);
            parent = div;
        }
        HtmlElement leaf = document.CreateElement("span");
        leaf.AppendChild(document.CreateTextNode("x"));
        parent.AppendChild(leaf);
        DocumentLayout layout = OnSmallStack(() => WebUnitLayout.LoadDocument(document));
        Assert.Null(layout.BorderBox(leaf));
        Assert.Equal(LayoutIssueKind.TreeDepth, Assert.Single(layout.Issues).Kind);
    }

    [Fact]
    public void Content_below_the_depth_limit_has_no_box_and_is_reported_once()
    {
        // Built in code: the parser itself stops nesting at 256 open elements.
        HtmlDocument document = HtmlDocument.Parse("<!DOCTYPE html><html><head></head><body></body></html>");
        HtmlElement parent = document.Body!;
        for (int level = 3; level <= LayoutLimits.MaxTreeDepth + 40; level++)
        {
            HtmlElement div = document.CreateElement("div");
            div.SetAttribute("id", $"e{level}");
            div.AppendChild(document.CreateTextNode("x"));
            parent.AppendChild(div);
            parent = div;
        }
        DocumentLayout layout = OnSmallStack(() => WebUnitLayout.LoadDocument(document));
        Assert.NotNull(layout.BorderBox(document.GetElementById($"e{LayoutLimits.MaxTreeDepth}")!));
        Assert.Null(layout.BorderBox(document.GetElementById($"e{LayoutLimits.MaxTreeDepth + 1}")!));
        LayoutIssue issue = Assert.Single(layout.Issues);
        Assert.Equal(LayoutIssueKind.TreeDepth, issue.Kind);
        Assert.Equal("div", issue.Subject);
        Assert.Equal(1, issue.Count);
    }
}
