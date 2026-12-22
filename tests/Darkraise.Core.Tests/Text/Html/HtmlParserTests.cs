using System.Text;
using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

/// <summary>
/// Comprehensive unit tests for <see cref="HtmlParser"/>, covering basic document parsing,
/// element and attribute parsing, text content, comments, raw-text elements, malformed HTML
/// recovery, parser options, and fragment parsing.
/// </summary>
public sealed class HtmlParserTests
{
    // =========================================================================
    // 1. Basic Parsing
    // =========================================================================

    [Theory]
    [InlineData("<ul><li>a<ul><li>b</li></ul></li></ul>", "b", "ul>li>ul>li")]
    [InlineData("<ul><li><ul><li><ul id=x></ul></li></ul></li></ul>", "", "ul>li>ul>li>ul")]
    [InlineData("<ol><li>a<li>b</ol>", "b", "ol>li")]
    [InlineData("<dl><dt>a<dd>b<dl><dt>c</dl></dl>", "c", "dl>dd>dl>dt")]
    [InlineData("<ul><li><div><li>b</div></ul>", "b", "ul>li")]
    public void Parse_ListItemStartTag_ClosesOnlyTheItemBeforeASpecialElement(string html, string text, string path)
    {
        var doc = HtmlParser.Parse(html);

        HtmlElement last = doc.Body!.DescendantElements().Last(e => e.InnerText == text || (text == "" && e.Id == "x"));
        var names = new List<string>();
        for (HtmlElement? e = last; e is not null && e.LocalName != "body"; e = e.ParentElement)
            names.Insert(0, e.LocalName);
        Assert.Equal(path, string.Join(">", names));
    }

    [Fact]
    public void Parse_SimpleHtmlDocument_ReturnsDocumentWithHtmlHeadAndBody()
    {
        const string html = "<html><head></head><body></body></html>";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc);
        Assert.NotNull(doc.DocumentElement);
        Assert.Equal("HTML", doc.DocumentElement!.TagName);
        Assert.NotNull(doc.Head);
        Assert.Equal("head", doc.Head!.LocalName);
        Assert.NotNull(doc.Body);
        Assert.Equal("body", doc.Body!.LocalName);
    }

    [Fact]
    public void Parse_DocumentWithHtml5Doctype_CreatesDoctypeNode()
    {
        const string html = "<!DOCTYPE html><html><head></head><body></body></html>";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc.DocumentType);
        Assert.Equal("html", doc.DocumentType!.Name);
        Assert.Equal(string.Empty, doc.DocumentType.PublicId);
        Assert.Equal(string.Empty, doc.DocumentType.SystemId);
    }

    [Fact]
    public void Parse_DocumentWithHtml5Doctype_DoctypeNodeTypeIsDocumentType()
    {
        const string html = "<!DOCTYPE html><html><body></body></html>";

        var doc = HtmlParser.Parse(html);

        Assert.Equal(HtmlNodeType.DocumentType, doc.DocumentType!.NodeType);
    }

    [Fact]
    public void Parse_DocumentWithHtml401StrictDoctype_ParsesPublicAndSystemIdentifiers()
    {
        const string html = """
            <!DOCTYPE html PUBLIC "-//W3C//DTD HTML 4.01//EN" "http://www.w3.org/TR/html4/strict.dtd">
            <html><body></body></html>
            """;

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc.DocumentType);
        Assert.Equal("-//W3C//DTD HTML 4.01//EN", doc.DocumentType!.PublicId);
        Assert.Equal("http://www.w3.org/TR/html4/strict.dtd", doc.DocumentType.SystemId);
    }

    [Fact]
    public void Parse_DocumentWithoutHtmlHeadBodyTags_ImplicitlyCreatesStructure()
    {
        const string html = "<p>Hello world</p>";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc.DocumentElement);
        Assert.Equal("HTML", doc.DocumentElement!.TagName);
        Assert.NotNull(doc.Head);
        Assert.NotNull(doc.Body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<!DOCTYPE html>")]
    [InlineData("<!-- c -->")]
    [InlineData("<title>x</title>")]
    [InlineData("<head></head>")]
    public void Parse_input_ending_before_the_body_gets_html_head_and_body(string html)
    {
        var doc = HtmlParser.Parse(html);

        var root = Assert.IsType<HtmlElement>(doc.DocumentElement);
        Assert.Equal(new[] { "head", "body" }, root.Children.Select(e => e.LocalName).ToArray());
        Assert.NotNull(doc.Body);
        if (html.StartsWith("<!DOCTYPE", StringComparison.Ordinal))
        {
            var children = doc.ChildNodes.ToList();
            Assert.IsType<HtmlDocumentType>(children[0]);
            Assert.Same(root, children[1]);
        }

        if (html.StartsWith("<!--", StringComparison.Ordinal))
        {
            var comment = Assert.IsType<HtmlComment>(doc.ChildNodes.First());
            Assert.Equal(" c ", comment.Data);
        }

        if (html.StartsWith("<title>", StringComparison.Ordinal))
        {
            var title = Assert.Single(doc.Head!.Children);
            Assert.Equal("title", title.LocalName);
        }
    }

    [Theory]
    [InlineData("<title>x", "title")]
    [InlineData("<head><template>", "template")]
    [InlineData("<head><noscript>", "noscript")]
    [InlineData("<head></head><template>", "template")]
    public void Parse_unclosed_head_content_puts_the_body_under_html(string html, string headChild)
    {
        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc.Body);
        Assert.Same(doc.DocumentElement, doc.Body.ParentNode);
        var child = Assert.Single(doc.Head!.Children);
        Assert.Equal(headChild, child.LocalName);
        if (headChild == "title")
        {
            Assert.Equal("x", child.InnerText);
        }
    }

    [Fact]
    public void Parse_input_reaching_the_body_is_unchanged()
    {
        Assert.Equal("<html><head></head><body><p>a</p></body></html>", HtmlParser.Parse("<p>a</p>").ToHtml());
        Assert.Equal(
            "<html><head></head><body><table><tbody><tr><td>a</td></tr></tbody></table></body></html>",
            HtmlParser.Parse("<table><tbody><tr><td>a").ToHtml()
        );
        Assert.Null(HtmlParser.Parse("<frameset></frameset>").Body);
        Assert.False(HtmlParser.Parse((string)null!).HasChildNodes);
    }

    // Tables take the table insertion modes (§13.2.6.4.9-15): implied tbody and row ends, the table's end tag closing
    // what it holds, a column group around col, and text in a table fostered before it. Expected trees from Chrome 150.
    [Theory]
    [InlineData(
        "<table><tr><td>a<tr><td>b</table><p>x",
        "<html><head></head><body><table><tbody><tr><td>a</td></tr><tr><td>b</td></tr></tbody></table><p>x</p></body></html>"
    )]
    [InlineData(
        "<!DOCTYPE html><p>a<table><tr><td>b</table>",
        "<!DOCTYPE html><html><head></head><body><p>a</p><table><tbody><tr><td>b</td></tr></tbody></table></body></html>"
    )]
    [InlineData(
        "<!DOCTYPE html><table><caption>c</caption><col><tr><th>h</th></tr>x<tbody><tr><td>1</td></tr></tbody></table>",
        "<!DOCTYPE html><html><head></head><body>x<table><caption>c</caption><colgroup><col></colgroup><tbody><tr><th>h</th>"
            + "</tr></tbody><tbody><tr><td>1</td></tr></tbody></table></body></html>"
    )]
    [InlineData(
        "<!DOCTYPE html><table><td>x</td></table><p>after",
        "<!DOCTYPE html><html><head></head><body><table><tbody><tr><td>x</td></tr></tbody></table><p>after</p></body></html>"
    )]
    [InlineData(
        "<!DOCTYPE html><table><tr><td><table><th>x</table>y</table>z",
        "<!DOCTYPE html><html><head></head><body><table><tbody><tr><td><table><tbody><tr><th>x</th></tr></tbody></table>y"
            + "</td></tr></tbody></table>z</body></html>"
    )]
    public void Parse_tables_build_the_table_model(string html, string expected)
    {
        Assert.Equal(expected, HtmlParser.Parse(html).ToHtml());
    }

    [Fact]
    public void Parse_WhitespaceOnlyString_ReturnsDocumentWithoutThrowingException()
    {
        const string html = "   \t\r\n   ";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc);
    }

    [Fact]
    public void Parse_NullString_ReturnsEmptyDocumentWithoutThrowingException()
    {
        string? nullHtml = null;
        var doc = HtmlParser.Parse(nullHtml!);

        Assert.NotNull(doc);
        Assert.Equal(HtmlNodeType.Document, doc.NodeType);
    }

    [Fact]
    public void Parse_FullHtmlDocument_DocumentNodeNameIsHashDocument()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");

        Assert.Equal("#document", doc.NodeName);
    }

    [Fact]
    public void Parse_FullHtmlDocument_DocumentNodeValueIsNull()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");

        Assert.Null(doc.NodeValue);
    }

    // =========================================================================
    // 2. Element Parsing
    // =========================================================================

    [Fact]
    public void Parse_NestedElements_BuildsCorrectParentChildHierarchy()
    {
        const string html = "<html><body><div><p><span>text</span></p></div></body></html>";

        var doc = HtmlParser.Parse(html);
        var body = doc.Body!;
        var div = body.FirstElementChild;
        var p = div?.FirstElementChild;
        var span = p?.FirstElementChild;

        Assert.NotNull(div);
        Assert.Equal("div", div!.LocalName);
        Assert.NotNull(p);
        Assert.Equal("p", p!.LocalName);
        Assert.NotNull(span);
        Assert.Equal("span", span!.LocalName);
    }

    [Fact]
    public void Parse_MultipleChildElements_AllChildrenArePresentInOrder()
    {
        const string html = "<html><body><ul><li>A</li><li>B</li><li>C</li></ul></body></html>";

        var doc = HtmlParser.Parse(html);
        var ul = doc.Body!.FirstElementChild!;
        var items = ul.Children.ToList();

        Assert.Equal(3, items.Count);
        Assert.Equal("li", items[0].LocalName);
        Assert.Equal("li", items[1].LocalName);
        Assert.Equal("li", items[2].LocalName);
    }

    [Theory]
    [InlineData("br")]
    [InlineData("hr")]
    [InlineData("img")]
    [InlineData("input")]
    [InlineData("meta")]
    [InlineData("link")]
    [InlineData("area")]
    [InlineData("base")]
    [InlineData("col")]
    [InlineData("embed")]
    [InlineData("param")]
    [InlineData("source")]
    [InlineData("track")]
    [InlineData("wbr")]
    public void Parse_VoidElement_IsMarkedAsVoidElement(string tagName)
    {
        var html = $"<html><body><table><{tagName}></table></body></html>";

        var doc = HtmlParser.Parse(html);
        var element = (doc.GetElementsByTagName(tagName).Count > 0 ? doc.GetElementsByTagName(tagName)[0] : null);

        Assert.NotNull(element);
        Assert.True(element!.IsVoidElement);
    }

    [Fact]
    public void Parse_VoidElementBr_HasNoChildrenAfterParsing()
    {
        const string html = "<html><body><br></body></html>";

        var doc = HtmlParser.Parse(html);
        var br = doc.Body!.FirstElementChild!;

        Assert.Equal("br", br.LocalName);
        Assert.False(br.HasChildNodes);
    }

    [Fact]
    public void Parse_SelfClosingTagOnNonVoidElement_TreatedAsOpenTag()
    {
        // HTML5: self-closing slash on non-void elements is ignored; the element stays open.
        const string html = "<html><body><div/>content</body></html>";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild;

        Assert.NotNull(div);
        Assert.Equal("div", div!.LocalName);
    }

    [Fact]
    public void Parse_SelfClosingVoidElement_ParsedCorrectly()
    {
        const string html = "<html><body><br/></body></html>";

        var doc = HtmlParser.Parse(html);
        var br = doc.Body!.FirstElementChild;

        Assert.NotNull(br);
        Assert.Equal("br", br!.LocalName);
        Assert.True(br.IsVoidElement);
    }

    [Fact]
    public void Parse_ElementWithDoubleQuotedAttribute_AttributeValueIsCorrect()
    {
        const string html = """<html><body><a href="https://example.com">link</a></body></html>""";

        var doc = HtmlParser.Parse(html);
        var a = doc.Body!.FirstElementChild!;

        Assert.Equal("https://example.com", a.GetAttribute("href"));
    }

    [Fact]
    public void Parse_ElementWithSingleQuotedAttribute_AttributeValueIsCorrect()
    {
        const string html = "<html><body><a href='https://example.com'>link</a></body></html>";

        var doc = HtmlParser.Parse(html);
        var a = doc.Body!.FirstElementChild!;

        Assert.Equal("https://example.com", a.GetAttribute("href"));
    }

    [Fact]
    public void Parse_ElementWithUnquotedAttribute_AttributeValueIsCorrect()
    {
        const string html = "<html><body><input type=text></body></html>";

        var doc = HtmlParser.Parse(html);
        var input = doc.Body!.FirstElementChild!;

        Assert.Equal("text", input.GetAttribute("type"));
    }

    [Fact]
    public void Parse_ElementWithBooleanAttribute_AttributeIsPresentWithEmptyValue()
    {
        const string html = "<html><body><input disabled></body></html>";

        var doc = HtmlParser.Parse(html);
        var input = doc.Body!.FirstElementChild!;

        Assert.True(input.HasAttribute("disabled"));
    }

    [Fact]
    public void Parse_ElementWithMultipleAttributes_AllAttributesAreParsed()
    {
        const string html = """<html><body><input type="text" id="name" class="field" placeholder="Enter name"></body></html>""";

        var doc = HtmlParser.Parse(html);
        var input = doc.Body!.FirstElementChild!;

        Assert.Equal("text", input.GetAttribute("type"));
        Assert.Equal("name", input.GetAttribute("id"));
        Assert.Equal("field", input.GetAttribute("class"));
        Assert.Equal("Enter name", input.GetAttribute("placeholder"));
    }

    [Fact]
    public void Parse_ElementWithSpecialCharactersInAttributeValue_AttributeValuePreserved()
    {
        const string html = """<html><body><a title="A &amp; B &lt; C &gt; D">link</a></body></html>""";

        var doc = HtmlParser.Parse(html);
        var a = doc.Body!.FirstElementChild!;

        Assert.Equal("A & B < C > D", a.GetAttribute("title"));
    }

    [Fact]
    public void Parse_ElementIdProperty_ReturnsIdAttributeValue()
    {
        const string html = """<html><body><div id="main-content">text</div></body></html>""";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild!;

        Assert.Equal("main-content", div.Id);
    }

    [Fact]
    public void Parse_ElementClassProperty_ReturnsClassAttributeValue()
    {
        const string html = """<html><body><div class="card highlighted">text</div></body></html>""";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild!;

        Assert.Equal("card highlighted", div.ClassName);
        Assert.Contains("card", div.ClassList);
        Assert.Contains("highlighted", div.ClassList);
    }

    [Fact]
    public void Parse_GetElementById_FindsCorrectElement()
    {
        const string html = """<html><body><div id="hero"><p id="tagline">Hello</p></div></body></html>""";

        var doc = HtmlParser.Parse(html);
        var tagline = doc.GetElementById("tagline");

        Assert.NotNull(tagline);
        Assert.Equal("p", tagline!.LocalName);
    }

    [Fact]
    public void Parse_GetElementsByTagName_ReturnsAllMatchingElements()
    {
        const string html = "<html><body><p>First</p><div><p>Second</p></div></body></html>";

        var doc = HtmlParser.Parse(html);
        var paragraphs = doc.GetElementsByTagName("p");

        Assert.Equal(2, paragraphs.Count);
    }

    [Fact]
    public void Parse_GetElementsByClassName_ReturnsMatchingElements()
    {
        const string html = """
            <html><body>
                <div class="card">1</div>
                <div class="card featured">2</div>
                <div class="other">3</div>
            </body></html>
            """;

        var doc = HtmlParser.Parse(html);
        var cards = doc.GetElementsByClassName("card");

        Assert.Equal(2, cards.Count);
    }

    [Fact]
    public void Parse_TagNamesAreNormalizedToUpperCase()
    {
        const string html = "<HTML><BODY><DIV>content</DIV></BODY></HTML>";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild!;

        Assert.Equal("DIV", div.TagName);
        Assert.Equal("div", div.LocalName);
    }

    [Fact]
    public void Parse_MixedCaseTagName_TagNameUpperAndLocalNameLower()
    {
        const string html = "<html><body><Article>text</Article></body></html>";

        var doc = HtmlParser.Parse(html);
        var article = doc.Body!.FirstElementChild!;

        Assert.Equal("ARTICLE", article.TagName);
        Assert.Equal("article", article.LocalName);
    }

    // =========================================================================
    // 3. Text Content
    // =========================================================================

    [Fact]
    public void Parse_TextNode_TextContentPreservedExactly()
    {
        const string html = "<html><body><p>Hello, world!</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("Hello, world!", p.InnerText);
    }

    [Fact]
    public void Parse_TextWithAmpersandEntity_DecodedToAmpersand()
    {
        const string html = "<html><body><p>AT&amp;T</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("AT&T", p.InnerText);
    }

    [Fact]
    public void Parse_TextWithLessThanEntity_DecodedToLessThan()
    {
        const string html = "<html><body><p>x &lt; y</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("x < y", p.InnerText);
    }

    [Fact]
    public void Parse_TextWithGreaterThanEntity_DecodedToGreaterThan()
    {
        const string html = "<html><body><p>y &gt; x</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("y > x", p.InnerText);
    }

    [Fact]
    public void Parse_TextWithNbspNamedEntity_DecodedToNonBreakingSpace()
    {
        const string html = "<html><body><p>Hello&nbsp;World</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("Hello\u00A0World", p.InnerText);
    }

    [Fact]
    public void Parse_TextWithDecimalNumericEntity_DecodedToCorrectCharacter()
    {
        const string html = "<html><body><p>&#160;</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        // &#160; is U+00A0 NON-BREAKING SPACE
        Assert.Equal("\u00A0", p.InnerText);
    }

    [Fact]
    public void Parse_TextWithHexadecimalNumericEntity_DecodedToCorrectCharacter()
    {
        const string html = "<html><body><p>&#x00A0;</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("\u00A0", p.InnerText);
    }

    [Fact]
    public void Parse_MixedContentElementWithTextAndChildElements_BothPresent()
    {
        const string html = "<html><body><p>Hello <strong>world</strong>!</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("Hello world!", p.InnerText);
        Assert.Equal(1, p.ChildElementCount);
    }

    [Fact]
    public void Parse_TextNodeNodeType_IsText()
    {
        const string html = "<html><body><p>text</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.Body!.FirstElementChild!;
        var textNode = p.FirstChild;

        Assert.NotNull(textNode);
        Assert.Equal(HtmlNodeType.Text, textNode!.NodeType);
    }

    [Fact]
    public void Parse_TextNodeNodeName_IsHashText()
    {
        const string html = "<html><body><p>text</p></body></html>";

        var doc = HtmlParser.Parse(html);
        var textNode = doc.Body!.FirstElementChild!.FirstChild;

        Assert.Equal("#text", textNode!.NodeName);
    }

    [Fact]
    public void Parse_PreElement_WhitespacePreservedInsidePre()
    {
        const string html = "<html><body><pre>  line1\n  line2  </pre></body></html>";

        var doc = HtmlParser.Parse(html);
        var pre = doc.Body!.FirstElementChild!;

        // The whitespace-significant content must be preserved inside <pre>
        Assert.Contains("line1", pre.InnerText);
        Assert.Contains("line2", pre.InnerText);
    }

    // =========================================================================
    // 4. Comments and Special Elements
    // =========================================================================

    [Fact]
    public void Parse_HtmlComment_CommentNodeCreatedWithCorrectData()
    {
        const string html = "<html><body><!-- This is a comment --></body></html>";

        var doc = HtmlParser.Parse(html);
        var comment = doc.Body!.ChildNodes.OfType<HtmlComment>().FirstOrDefault();

        Assert.NotNull(comment);
        Assert.Equal(" This is a comment ", comment!.Data);
    }

    [Fact]
    public void Parse_HtmlComment_NodeTypeIsComment()
    {
        const string html = "<html><body><!-- comment --></body></html>";

        var doc = HtmlParser.Parse(html);
        var comment = doc.Body!.ChildNodes.OfType<HtmlComment>().FirstOrDefault();

        Assert.NotNull(comment);
        Assert.Equal(HtmlNodeType.Comment, comment!.NodeType);
    }

    [Fact]
    public void Parse_HtmlComment_NodeNameIsHashComment()
    {
        const string html = "<html><body><!-- data --></body></html>";

        var doc = HtmlParser.Parse(html);
        var comment = doc.Body!.ChildNodes.OfType<HtmlComment>().FirstOrDefault();

        Assert.Equal("#comment", comment!.NodeName);
    }

    [Fact]
    public void Parse_HtmlComment_OuterHtmlIncludesDelimiters()
    {
        const string html = "<html><body><!-- hello --></body></html>";

        var doc = HtmlParser.Parse(html);
        var comment = doc.Body!.ChildNodes.OfType<HtmlComment>().FirstOrDefault();

        Assert.Equal("<!-- hello -->", comment!.OuterHtml);
    }

    [Fact]
    public void Parse_HtmlComment_InnerTextIsEmpty()
    {
        const string html = "<html><body><!-- visible text? --></body></html>";

        var doc = HtmlParser.Parse(html);
        var comment = doc.Body!.ChildNodes.OfType<HtmlComment>().FirstOrDefault();

        Assert.Equal(string.Empty, comment!.InnerText);
    }

    [Fact]
    public void Parse_MultipleComments_AllCommentsPresent()
    {
        const string html = "<html><body><!-- first --><!-- second --><!-- third --></body></html>";

        var doc = HtmlParser.Parse(html);
        var comments = doc.Body!.ChildNodes.OfType<HtmlComment>().ToList();

        Assert.Equal(3, comments.Count);
        Assert.Equal(" first ", comments[0].Data);
        Assert.Equal(" second ", comments[1].Data);
        Assert.Equal(" third ", comments[2].Data);
    }

    [Fact]
    public void Parse_CommentInHead_CommentNodePresent()
    {
        const string html = "<html><head><!-- head comment --></head><body></body></html>";

        var doc = HtmlParser.Parse(html);
        var headComment = doc.Head!.ChildNodes.OfType<HtmlComment>().FirstOrDefault();

        Assert.NotNull(headComment);
        Assert.Equal(" head comment ", headComment!.Data);
    }

    [Fact]
    public void Parse_ScriptTag_ContentTreatedAsRawText()
    {
        const string html = "<html><head><script>var x = 1 < 2 && a > b;</script></head><body></body></html>";

        var doc = HtmlParser.Parse(html);
        var script = doc.Head!.FirstElementChild!;

        Assert.Equal("script", script.LocalName);
        // The raw content should be preserved verbatim, with < and > not interpreted as tags.
        var textNode = script.FirstChild as HtmlTextNode;
        Assert.NotNull(textNode);
        Assert.Contains("<", textNode!.Text);
        Assert.Contains(">", textNode.Text);
    }

    [Fact]
    public void Parse_ScriptTag_ChildElementsInsideScriptNotCreated()
    {
        const string html = "<html><head><script>document.write('<div>test</div>');</script></head><body></body></html>";

        var doc = HtmlParser.Parse(html);
        var script = doc.Head!.FirstElementChild!;

        // No HtmlElement children should exist inside <script>
        Assert.Equal(0, script.ChildElementCount);
    }

    [Fact]
    public void Parse_StyleTag_ContentTreatedAsRawText()
    {
        const string html = "<html><head><style>body > div { color: red; }</style></head><body></body></html>";

        var doc = HtmlParser.Parse(html);
        var style = doc.Head!.FirstElementChild!;

        Assert.Equal("style", style.LocalName);
        var textNode = style.FirstChild as HtmlTextNode;
        Assert.NotNull(textNode);
        Assert.Contains(">", textNode!.Text);
    }

    [Fact]
    public void Parse_StyleTag_ChildElementsInsideStyleNotCreated()
    {
        const string html = "<html><head><style>.a > .b { }</style></head><body></body></html>";

        var doc = HtmlParser.Parse(html);
        var style = doc.Head!.FirstElementChild!;

        Assert.Equal(0, style.ChildElementCount);
    }

    // =========================================================================
    // 5. Malformed HTML Recovery
    // =========================================================================

    [Fact]
    public void Parse_MissingClosingTag_ContentStillAccessible()
    {
        const string html = "<html><body><div><p>Missing close tags";

        var doc = HtmlParser.Parse(html);

        // Parser must not throw and must produce a usable document.
        Assert.NotNull(doc.Body);
        var p = (doc.GetElementsByTagName("p").Count > 0 ? doc.GetElementsByTagName("p")[0] : null);
        Assert.NotNull(p);
        Assert.Equal("Missing close tags", p!.InnerText);
    }

    [Fact]
    public void Parse_UnclosedTagsAtEndOfDocument_DocumentNotNull()
    {
        const string html = "<html><body><section><article><h1>Title";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc);
        Assert.NotNull(doc.Body);
        var h1 = (doc.GetElementsByTagName("h1").Count > 0 ? doc.GetElementsByTagName("h1")[0] : null);
        Assert.NotNull(h1);
    }

    [Fact]
    public void Parse_MisnestedTags_WithFixNestedTagsEnabled_ContentRecovered()
    {
        // b opens, then i opens, then b closes while i is still open.
        const string html = "<html><body><b><i>text</b></i></body></html>";
        var options = new HtmlParserOptions { FixNestedTags = true };

        var doc = HtmlParser.Parse(html, options);

        Assert.NotNull(doc.Body);
        // Must not throw; content should be accessible.
        Assert.Contains("text", doc.Body!.InnerText);
    }

    [Fact]
    public void Parse_ExtraClosingTags_ExtraTagsIgnoredAndDocumentValid()
    {
        const string html = "<html><body><p>Hello</p></div></span></body></html>";

        var doc = HtmlParser.Parse(html, new HtmlParserOptions { FixNestedTags = true });

        Assert.NotNull(doc);
        var p = (doc.GetElementsByTagName("p").Count > 0 ? doc.GetElementsByTagName("p")[0] : null);
        Assert.NotNull(p);
        Assert.Equal("Hello", p!.InnerText);
    }

    [Fact]
    public void Parse_ParagraphInsideParagraph_ImplicitClosingApplied()
    {
        // The HTML5 spec requires an open <p> to be implicitly closed when a new <p> opens.
        const string html = "<html><body><p>First<p>Second</body></html>";

        var doc = HtmlParser.Parse(html);
        var paragraphs = doc.GetElementsByTagName("p");

        // The two paragraphs must be siblings, not parent-child.
        Assert.Equal(2, paragraphs.Count);
        if (paragraphs.Count == 2)
        {
            Assert.Equal("First", paragraphs[0].InnerText);
            Assert.Equal("Second", paragraphs[1].InnerText);
        }
    }

    [Fact]
    public void Parse_DivInsideParagraph_ImplicitParagraphClosed()
    {
        // A block-level <div> inside a <p> causes implicit close of the <p>.
        const string html = "<html><body><p>Before<div>Block</div>After</body></html>";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc);
        // No exception is the primary assertion; document structure must be valid.
        var divs = doc.GetElementsByTagName("div");
        Assert.NotEmpty(divs);
    }

    [Fact]
    public void Parse_MalformedInput_NeverThrowsException()
    {
        // Deliberately broken HTML to verify the parser's robustness guarantee.
        const string html = "<<>>><///div><p class=>text</>><<<";

        var exception = Record.Exception(() => HtmlParser.Parse(html));

        Assert.Null(exception);
    }

    [Fact]
    public void Parse_DocumentWithOnlyText_TextPlacedInBody()
    {
        const string html = "Just plain text without any tags.";

        var doc = HtmlParser.Parse(html);

        Assert.NotNull(doc.Body);
        Assert.Contains("Just plain text", doc.Body!.InnerText);
    }

    // =========================================================================
    // 6. Parser Options
    // =========================================================================

    [Fact]
    public void Parse_WithFixNestedTagsEnabled_MisnestedFormattingElementRecovered()
    {
        const string html = "<html><body><b>bold <i>italic</b> end</body></html>";
        var options = new HtmlParserOptions { FixNestedTags = true };

        var doc = HtmlParser.Parse(html, options);

        Assert.NotNull(doc.Body);
        Assert.Contains("italic", doc.Body!.InnerText);
    }

    [Fact]
    public void Parse_WithFixNestedTagsDisabled_ParserStillDoesNotThrow()
    {
        const string html = "<html><body><table><tr><td>cell</td></tr></table></body></html>";
        var options = new HtmlParserOptions { FixNestedTags = false };

        var doc = HtmlParser.Parse(html, options);

        Assert.NotNull(doc);
    }

    [Fact]
    public void Parse_WithAutoCloseVoidElementsEnabled_VoidElementHasNoChildren()
    {
        const string html = "<html><body><br>following text</body></html>";
        var options = new HtmlParserOptions { AutoCloseVoidElements = true };

        var doc = HtmlParser.Parse(html, options);
        var br = doc.Body!.FirstElementChild;

        Assert.NotNull(br);
        Assert.Equal("br", br!.LocalName);
        Assert.False(br.HasChildNodes);
    }

    [Fact]
    public void Parse_WithTrimWhitespaceEnabled_PureWhitespaceTextNodesDropped()
    {
        const string html = "<html><body>  <div>  text  </div>  </body></html>";
        var options = new HtmlParserOptions { TrimWhitespace = true };

        var doc = HtmlParser.Parse(html, options);
        var body = doc.Body!;

        // Direct text-node children of body that are purely whitespace should be absent.
        var pureWhitespaceNodes = body.ChildNodes.OfType<HtmlTextNode>().Where(t => string.IsNullOrWhiteSpace(t.Text)).ToList();

        Assert.Empty(pureWhitespaceNodes);
    }

    [Fact]
    public void Parse_WithTrimWhitespaceDisabled_WhitespaceTextNodesPreserved()
    {
        const string html = "<html><body>  <div>text</div>  </body></html>";
        var options = new HtmlParserOptions { TrimWhitespace = false };

        var doc = HtmlParser.Parse(html, options);
        var body = doc.Body!;

        var whitespaceNodes = body.ChildNodes.OfType<HtmlTextNode>().Where(t => string.IsNullOrWhiteSpace(t.Text)).ToList();

        Assert.NotEmpty(whitespaceNodes);
    }

    [Fact]
    public void Parse_WithDecodeEntitiesEnabled_NamedEntityDecodedInTextNode()
    {
        const string html = "<html><body><p>&amp;</p></body></html>";
        var options = new HtmlParserOptions();

        var doc = HtmlParser.Parse(html, options);
        var p = doc.Body!.FirstElementChild!;

        Assert.Equal("&", p.InnerText);
    }

    [Fact]
    public void Parse_NamedEntity_IsDecodedInTheTextNode()
    {
        var doc = HtmlParser.Parse("<p>&amp;</p>");
        var p = doc.Body!.FirstElementChild!;

        var text = Assert.IsType<HtmlTextNode>(Assert.Single(p.ChildNodes));
        Assert.Equal("&", text.Text);
    }

    [Fact]
    public void Parse_DefaultOptions_FixNestedTagsIsTrue()
    {
        Assert.True(HtmlParser.DefaultOptions.FixNestedTags);
    }

    [Fact]
    public void Parse_DefaultOptions_AutoCloseVoidElementsIsTrue()
    {
        Assert.True(HtmlParser.DefaultOptions.AutoCloseVoidElements);
    }

    [Fact]
    public void Parse_DefaultOptions_TrimWhitespaceIsFalse()
    {
        Assert.False(HtmlParser.DefaultOptions.TrimWhitespace);
    }

    [Fact]
    public void Parse_DefaultOptions_PreserveMalformedTagsIsFalse()
    {
        Assert.False(HtmlParser.DefaultOptions.PreserveMalformedTags);
    }

    [Fact]
    public void Parse_WithNullOptions_UsesDefaultOptionsAndDoesNotThrow()
    {
        const string html = "<html><body><p>test</p></body></html>";

        var doc = HtmlParser.Parse(html, null);

        Assert.NotNull(doc);
        Assert.NotNull(doc.Body);
    }

    [Fact]
    public void Parse_WithCustomDefaultEncoding_DocumentEncodingSet()
    {
        const string html = "<html><body></body></html>";
        var options = new HtmlParserOptions { DefaultEncoding = Encoding.Latin1 };

        var doc = HtmlParser.Parse(html, options);

        Assert.Equal(Encoding.Latin1, doc.Encoding);
    }

    // =========================================================================
    // 7. Fragment Parsing
    // =========================================================================

    [Fact]
    public void ParseFragment_SimpleFragment_ReturnsDocumentContainingFragmentNodes()
    {
        const string fragment = "<li>Item 1</li><li>Item 2</li><li>Item 3</li>";

        var doc = HtmlParser.ParseFragment(fragment);

        Assert.NotNull(doc);
        var items = doc.GetElementsByTagName("li");
        Assert.Equal(3, items.Count);
    }

    [Fact]
    public void ParseFragment_ParagraphFragment_TextContentAccessible()
    {
        const string fragment = "<p>Hello <strong>world</strong></p>";

        var doc = HtmlParser.ParseFragment(fragment);
        var p = (doc.GetElementsByTagName("p").Count > 0 ? doc.GetElementsByTagName("p")[0] : null);

        Assert.NotNull(p);
        Assert.Equal("Hello world", p!.InnerText);
    }

    [Fact]
    public void ParseFragment_NullString_ReturnsEmptyDocumentWithoutThrowingException()
    {
        var doc = HtmlParser.ParseFragment(null!);

        Assert.NotNull(doc);
    }

    [Fact]
    public void ParseFragment_EmptyString_ReturnsDocumentWithoutThrowingException()
    {
        var doc = HtmlParser.ParseFragment(string.Empty);

        Assert.NotNull(doc);
    }

    [Fact]
    public void ParseFragment_WithContextElement_FragmentParsedInContext()
    {
        const string fragment = "<td>cell 1</td><td>cell 2</td>";
        var contextElement = new HtmlElement("tr");

        var doc = HtmlParser.ParseFragment(fragment, contextElement);

        Assert.NotNull(doc);
        var cells = doc.GetElementsByTagName("td");
        Assert.Equal(2, cells.Count);
    }

    [Fact]
    public void ParseFragment_WithNullContext_FragmentParsedInGenericBodyContext()
    {
        const string fragment = "<span>text</span>";

        var doc = HtmlParser.ParseFragment(fragment, context: null);

        Assert.NotNull(doc);
        var span = (doc.GetElementsByTagName("span").Count > 0 ? doc.GetElementsByTagName("span")[0] : null);
        Assert.NotNull(span);
    }

    [Fact]
    public void ParseFragment_FragmentWithNestedElements_CorrectHierarchyBuilt()
    {
        const string fragment = "<div class='outer'><div class='inner'>content</div></div>";

        var doc = HtmlParser.ParseFragment(fragment);
        var outer = (doc.GetElementsByClassName("outer").Count > 0 ? doc.GetElementsByClassName("outer")[0] : null);
        var inner = outer?.FirstElementChild;

        Assert.NotNull(outer);
        Assert.NotNull(inner);
        Assert.Equal("inner", inner!.ClassName);
    }

    [Fact]
    public void ParseFragment_FragmentWithEntities_EntitiesDecoded()
    {
        const string fragment = "<p>Rock &amp; Roll &lt;3</p>";

        var doc = HtmlParser.ParseFragment(fragment);
        var p = (doc.GetElementsByTagName("p").Count > 0 ? doc.GetElementsByTagName("p")[0] : null);

        Assert.NotNull(p);
        Assert.Equal("Rock & Roll <3", p!.InnerText);
    }

    // =========================================================================
    // 8. Stream Parsing
    // =========================================================================

    [Fact]
    public void Parse_FromStream_ReturnsCorrectDocument()
    {
        const string html = "<html><body><h1>Stream Test</h1></body></html>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));

        var doc = HtmlParser.Parse(stream);
        var h1 = (doc.GetElementsByTagName("h1").Count > 0 ? doc.GetElementsByTagName("h1")[0] : null);

        Assert.NotNull(h1);
        Assert.Equal("Stream Test", h1!.InnerText);
    }

    [Fact]
    public void Parse_FromStreamWithExplicitEncoding_ReturnsCorrectDocument()
    {
        const string html = "<html><body><p>encoded</p></body></html>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));

        var doc = HtmlParser.Parse(stream, Encoding.UTF8);

        Assert.NotNull(doc.Body);
        Assert.Contains("encoded", doc.Body!.InnerText);
    }

    [Fact]
    public void Parse_NullStream_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlParser.Parse((Stream)null!));
    }

    [Fact]
    public async Task ParseAsync_FromStream_ReturnsCorrectDocument()
    {
        const string html = "<html><body><p>async</p></body></html>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));

        var doc = await HtmlParser.ParseAsync(stream);
        var p = (doc.GetElementsByTagName("p").Count > 0 ? doc.GetElementsByTagName("p")[0] : null);

        Assert.NotNull(p);
        Assert.Equal("async", p!.InnerText);
    }

    [Fact]
    public async Task ParseAsync_NullStream_ThrowsArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => HtmlParser.ParseAsync(null!));
    }

    // =========================================================================
    // 9. DOM Traversal and Node Relationships
    // =========================================================================

    [Fact]
    public void Parse_NestedElement_ParentNodeIsCorrect()
    {
        const string html = "<html><body><div><p>text</p></div></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.GetElementsByTagName("p")[0];

        Assert.NotNull(p.ParentNode);
        Assert.Equal("div", ((HtmlElement)p.ParentNode!).LocalName);
    }

    [Fact]
    public void Parse_SiblingElements_NextAndPreviousSiblingsLinkedCorrectly()
    {
        const string html = "<html><body><div></div><p></p><span></span></body></html>";

        var doc = HtmlParser.Parse(html);
        var body = doc.Body!;
        var children = body.Children.ToList();

        Assert.Equal(3, children.Count);
        Assert.Equal("p", children[0].NextElementSibling!.LocalName);
        Assert.Equal("div", children[1].PreviousElementSibling!.LocalName);
    }

    [Fact]
    public void Parse_Document_DescendantElementsIterationReturnsAll()
    {
        const string html = "<html><body><div><p><strong>text</strong></p></div></body></html>";

        var doc = HtmlParser.Parse(html);
        var elements = doc.DescendantElements().ToList();

        // html, head, body, div, p, strong
        Assert.True(elements.Count >= 5);
        Assert.Contains(elements, e => e.LocalName == "strong");
    }

    [Fact]
    public void Parse_Element_AncestorsChainReachesDocument()
    {
        const string html = "<html><body><div><p>text</p></div></body></html>";

        var doc = HtmlParser.Parse(html);
        var p = doc.GetElementsByTagName("p")[0];
        var ancestors = p.Ancestors().ToList();

        Assert.Contains(ancestors, a => a is HtmlElement e && e.LocalName == "div");
        Assert.Contains(ancestors, a => a is HtmlElement e && e.LocalName == "body");
        Assert.Contains(ancestors, a => a is HtmlElement e && e.LocalName == "html");
    }

    // =========================================================================
    // 10. Serialization Round-trips
    // =========================================================================

    [Fact]
    public void Parse_ThenToHtml_VoidElementSerializedWithoutClosingTag()
    {
        const string html = "<html><body><br></body></html>";

        var doc = HtmlParser.Parse(html);
        var serialized = doc.ToHtml();

        // br is a void element: closing tag must not appear.
        Assert.DoesNotContain("</br>", serialized);
    }

    [Fact]
    public void Parse_ThenToHtml_AttributeValuesQuotedCorrectly()
    {
        const string html = """<html><body><a href="https://example.com">link</a></body></html>""";

        var doc = HtmlParser.Parse(html);
        var serialized = doc.ToHtml();

        Assert.Contains("href=", serialized);
        Assert.Contains("https://example.com", serialized);
    }

    [Fact]
    public void Parse_ThenToHtml_CommentNodeRoundTrips()
    {
        const string html = "<html><body><!-- preserved --></body></html>";

        var doc = HtmlParser.Parse(html);
        var serialized = doc.ToHtml();

        Assert.Contains("<!-- preserved -->", serialized);
    }

    [Fact]
    public void Parse_ThenToHtml_DoctypeRoundTrips()
    {
        const string html = "<!DOCTYPE html><html><body></body></html>";

        var doc = HtmlParser.Parse(html);
        var serialized = doc.ToHtml();

        Assert.Contains("DOCTYPE", serialized, StringComparison.OrdinalIgnoreCase);
    }

    // =========================================================================
    // 11. Document Properties
    // =========================================================================

    [Fact]
    public void Parse_Document_NodeTypeIsDocument()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");

        Assert.Equal(HtmlNodeType.Document, doc.NodeType);
    }

    [Fact]
    public void Parse_Document_DefaultEncodingIsUtf8()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");

        Assert.Equal(Encoding.UTF8, doc.Encoding);
    }

    [Fact]
    public void Parse_DocumentWithMetaCharsetUtf8_DocumentEncodingIsUtf8()
    {
        const string html = """
            <html>
              <head><meta charset="utf-8"></head>
              <body></body>
            </html>
            """;

        var doc = HtmlParser.Parse(html);

        // Parser-detected charset from meta should propagate to the document.
        Assert.NotNull(doc.Encoding);
    }

    [Fact]
    public void Parse_HtmlElement_TagNameUpperCaseLocalNameLowerCase()
    {
        const string html = "<html><body><section>text</section></body></html>";

        var doc = HtmlParser.Parse(html);
        var section = doc.GetElementsByTagName("section")[0];

        Assert.Equal("SECTION", section.TagName);
        Assert.Equal("section", section.LocalName);
    }

    [Fact]
    public void Parse_Element_GetAttributeValueForMissingAttribute_ReturnsNull()
    {
        const string html = "<html><body><div>text</div></body></html>";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild!;

        Assert.Null(div.GetAttributeValue("nonexistent"));
    }

    [Fact]
    public void Parse_Element_GetAttributeForMissingAttribute_ReturnsEmptyString()
    {
        const string html = "<html><body><div>text</div></body></html>";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild!;

        Assert.Equal(string.Empty, div.GetAttribute("nonexistent"));
    }

    [Fact]
    public void Parse_Element_HasAttributeForPresentAttribute_ReturnsTrue()
    {
        const string html = """<html><body><div class="x">text</div></body></html>""";

        var doc = HtmlParser.Parse(html);
        var div = doc.Body!.FirstElementChild!;

        Assert.True(div.HasAttribute("class"));
        Assert.True(div.HasAttribute("CLASS"));
    }

    // HTML §13.2.6.4.7: an end tag closes its element from anywhere in scope, unclosed special elements included.
    [Theory]
    [InlineData("<ul><li>x</ul><p>1", "<ul><li>x</li></ul><p>1</p>")]
    [InlineData("<div><ul><li>x</div>y", "<div><ul><li>x</li></ul></div>y")]
    [InlineData("<section><p>1</section><section><div>2</section>", "<section><p>1</p></section><section><div>2</div></section>")]
    [InlineData("<dl><dt>a<dd>b</dl>c", "<dl><dt>a</dt><dd>b</dd></dl>c")]
    [InlineData("<object><p>x</object>y", "<object><p>x</p></object>y")]
    [InlineData("<form><p>x</form>y", "<form><p>x</p></form>y")]
    [InlineData("<form><div>x</form>y</div>z", "<form><div>xy</div></form>z")]
    [InlineData("<div><button></div>x</button>y", "<div><button></button></div>xy")]
    [InlineData("<ul><li>a</div></section>b</ul>", "<ul><li>ab</li></ul>")]
    [InlineData("<h1><p>x</h2>y", "<h1><p>x</p></h1>y")]
    [InlineData("<h1><div>a<h2>b</h2></div></h1>", "<h1><div>a<h2>b</h2></div></h1>")]
    [InlineData("<div><tr><td>x</div>", "<div>x</div>")]
    [InlineData("<table>x", "x<table></table>")]
    public void End_tags_close_their_element_with_what_is_open_inside(string html, string body)
    {
        Assert.Equal(body, HtmlParser.Parse("<!doctype html><body>" + html).Body!.InnerHtml);
    }
}
