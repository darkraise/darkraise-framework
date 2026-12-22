using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlFragmentTests
{
    private static HtmlElement Context(string markup, string id) => HtmlParser.Parse(markup).GetElementById(id)!;

    [Fact]
    public void A_fragment_parse_gives_the_contexts_new_children_owned_by_its_document()
    {
        var context = Context("<div id=a></div>", "a");

        var fragment = HtmlParser.ParseFragmentInto("<b>x</b>text<!--c-->", context);

        Assert.Equal(HtmlNodeType.DocumentFragment, fragment.NodeType);
        Assert.Equal("#document-fragment", fragment.NodeName);
        Assert.Equal(3, fragment.ChildCount);
        Assert.Equal("<b>x</b>text<!--c-->", fragment.InnerHtml);
        Assert.Equal(fragment.InnerHtml, fragment.OuterHtml);
        Assert.Equal("xtext", fragment.InnerText);
        Assert.Same(context.OwnerDocument, fragment.OwnerDocument);
        Assert.All(fragment.ChildNodes, node => Assert.Same(context.OwnerDocument, node.OwnerDocument));
    }

    [Fact]
    public void A_table_row_context_parses_cells()
    {
        var context = Context("<table><tr id=r></tr></table>", "r");

        var fragment = HtmlParser.ParseFragmentInto("<td>1</td><td>2</td>", context);

        Assert.Equal("<td>1</td><td>2</td>", fragment.InnerHtml);
    }

    [Fact]
    public void A_template_context_parses_into_the_fragment()
    {
        var context = Context("<template id=t></template>", "t");

        var fragment = HtmlParser.ParseFragmentInto("<p>a</p>", context);

        Assert.Equal("<p>a</p>", fragment.InnerHtml);
    }

    [Theory]
    [InlineData("textarea", "<b>a</b> &amp; </textarea>b", "<b>a</b> & </textarea>b")]
    [InlineData("title", "a<b>c", "a<b>c")]
    [InlineData("style", "a{content:\"<b>&amp;\"}", "a{content:\"<b>&amp;\"}")]
    [InlineData("script", "<p>1</p>", "<p>1</p>")]
    [InlineData("iframe", "<p>1</p>", "<p>1</p>")]
    [InlineData("plaintext", "<p>1</plaintext>", "<p>1</plaintext>")]
    public void The_text_of_a_raw_text_context_is_not_markup(string context, string html, string text)
    {
        var fragment = HtmlParser.ParseFragmentInto(html, new HtmlElement(context));

        Assert.Equal(text, Assert.IsType<HtmlTextNode>(Assert.Single(fragment.ChildNodes)).Text);
    }

    // The context element is not among the open elements.
    [Theory]
    [InlineData("p", "<div>x</div>y", "<div>x</div>y")]
    [InlineData("p", "a</p>b", "a<p></p>b")]
    [InlineData("li", "a</li><li>b</li>c", "a<li>b</li>c")]
    [InlineData("h1", "<h2>x</h2>y", "<h2>x</h2>y")]
    [InlineData("ul", "a</ul><li>b", "a<li>b</li>")]
    [InlineData("td", "a</td>b<td>c", "abc")]
    [InlineData("table", "<tr><td>x</table>y", "<tbody><tr><td>xy</td></tr></tbody>")]
    [InlineData("thead", "x<tr>y<td>z", "x<tr><td>z</td></tr>y")]
    [InlineData("tr", "a</table>b", "ab")]
    [InlineData("colgroup", "<col>x</colgroup><col>", "<col><col>")]
    [InlineData("option", "<option>b", "<option>b</option>")]
    public void Nothing_in_a_fragment_closes_its_context(string context, string html, string expected)
    {
        Assert.Equal(expected, HtmlParser.ParseFragmentInto(html, new HtmlElement(context)).InnerHtml);
    }

    [Fact]
    public void Appending_a_fragment_moves_its_children_and_leaves_it_empty()
    {
        var context = Context("<div id=a><i>0</i></div>", "a");
        var fragment = HtmlParser.ParseFragmentInto("<b>1</b><b>2</b>", context);

        context.AppendChild(fragment);

        Assert.False(fragment.HasChildNodes);
        Assert.Equal("<i>0</i><b>1</b><b>2</b>", context.InnerHtml);
        Assert.Null(fragment.ParentNode);
    }

    [Fact]
    public void Inserting_a_fragment_before_a_child_keeps_its_order()
    {
        var context = Context("<div id=a><i>0</i></div>", "a");
        var fragment = HtmlParser.ParseFragmentInto("<b>1</b><b>2</b>", context);

        context.InsertBefore(fragment, context.FirstChild);

        Assert.Equal("<b>1</b><b>2</b><i>0</i>", context.InnerHtml);
    }

    [Fact]
    public void A_fragment_cannot_be_inserted_into_its_own_descendant()
    {
        var context = Context("<div id=a></div>", "a");
        var fragment = HtmlParser.ParseFragmentInto("<b>1</b>", context);

        Assert.Throws<HtmlDomException>(() => fragment.FirstChild!.AppendChild(fragment));
        Assert.Equal("<b>1</b>", fragment.InnerHtml);
    }

    [Fact]
    public void A_deep_clone_of_a_fragment_copies_its_children()
    {
        var fragment = HtmlParser.ParseFragmentInto("<b>1</b>x", Context("<div id=a></div>", "a"));

        var clone = (HtmlDocumentFragment)fragment.Clone(deep: true);

        Assert.Equal("<b>1</b>x", clone.InnerHtml);
        Assert.NotSame(fragment.FirstChild, clone.FirstChild);
        Assert.False(((HtmlDocumentFragment)fragment.Clone(deep: false)).HasChildNodes);
    }
}
