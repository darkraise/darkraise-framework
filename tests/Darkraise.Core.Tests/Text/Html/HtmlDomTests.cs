using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Text.Html;

// =============================================================================
// HtmlDocument tests
// =============================================================================

public class HtmlDocumentTests
{
    [Fact]
    public void NewDocument_IsEmpty()
    {
        var doc = new HtmlDocument();

        Assert.Equal(HtmlNodeType.Document, doc.NodeType);
        Assert.Equal("#document", doc.NodeName);
        Assert.Null(doc.NodeValue);
        Assert.False(doc.HasChildNodes);
        Assert.Equal(0, doc.ChildCount);
    }

    [Fact]
    public void NewDocument_OwnerDocumentIsNull()
    {
        var doc = new HtmlDocument();

        Assert.Null(doc.OwnerDocument);
    }

    [Fact]
    public void NewDocument_DocumentElementIsNull_WhenNoChildren()
    {
        var doc = new HtmlDocument();

        Assert.Null(doc.DocumentElement);
    }

    [Fact]
    public void DocumentElement_ReturnsFirstElementChild()
    {
        var doc = new HtmlDocument();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);

        Assert.Same(html, doc.DocumentElement);
    }

    [Fact]
    public void DocumentElement_SkipsNonElementChildren()
    {
        var doc = new HtmlDocument();
        var doctype = doc.CreateDocumentType("html");
        var html = doc.CreateElement("html");
        doc.AppendChild(doctype);
        doc.AppendChild(html);

        Assert.Same(html, doc.DocumentElement);
    }

    [Fact]
    public void Head_ReturnsFirstHeadElement()
    {
        var doc = new HtmlDocument();
        var html = doc.CreateElement("html");
        var head = doc.CreateElement("head");
        html.AppendChild(head);
        doc.AppendChild(html);

        Assert.Same(head, doc.Head);
    }

    [Fact]
    public void Head_ReturnsNull_WhenNoHeadPresent()
    {
        var doc = new HtmlDocument();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);

        Assert.Null(doc.Head);
    }

    [Fact]
    public void Body_ReturnsFirstBodyElement()
    {
        var doc = new HtmlDocument();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        html.AppendChild(body);
        doc.AppendChild(html);

        Assert.Same(body, doc.Body);
    }

    [Fact]
    public void Body_ReturnsNull_WhenNoBodyPresent()
    {
        var doc = new HtmlDocument();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);

        Assert.Null(doc.Body);
    }

    [Fact]
    public void GetElementById_ReturnsMatchingElement()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        div.SetAttribute("id", "main");
        doc.AppendChild(div);

        var found = doc.GetElementById("main");

        Assert.Same(div, found);
    }

    [Fact]
    public void GetElementById_ReturnsNull_WhenNotFound()
    {
        var doc = new HtmlDocument();
        doc.AppendChild(doc.CreateElement("div"));

        Assert.Null(doc.GetElementById("missing"));
    }

    [Fact]
    public void GetElementById_ReturnsNull_ForNullOrEmptyId()
    {
        var doc = new HtmlDocument();

        Assert.Null(doc.GetElementById(string.Empty));
    }

    [Fact]
    public void GetElementById_IsCaseSensitive()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        div.SetAttribute("id", "Main");
        doc.AppendChild(div);

        Assert.Null(doc.GetElementById("main"));
        Assert.Same(div, doc.GetElementById("Main"));
    }

    [Fact]
    public void GetElementsByTagName_ReturnsAllMatchingElements()
    {
        var doc = new HtmlDocument();
        var root = doc.CreateElement("div");
        var span1 = doc.CreateElement("span");
        var span2 = doc.CreateElement("span");
        var p = doc.CreateElement("p");
        root.AppendChild(span1);
        root.AppendChild(p);
        root.AppendChild(span2);
        doc.AppendChild(root);

        var spans = doc.GetElementsByTagName("span");

        Assert.Equal(2, spans.Count);
        Assert.Same(span1, spans[0]);
        Assert.Same(span2, spans[1]);
    }

    [Fact]
    public void GetElementsByTagName_IsCaseInsensitive()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        doc.AppendChild(div);

        Assert.Single(doc.GetElementsByTagName("DIV"));
        Assert.Single(doc.GetElementsByTagName("div"));
        Assert.Single(doc.GetElementsByTagName("Div"));
    }

    [Fact]
    public void GetElementsByTagName_Wildcard_ReturnsAllElements()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        var span = doc.CreateElement("span");
        div.AppendChild(span);
        doc.AppendChild(div);

        var all = doc.GetElementsByTagName("*");

        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void GetElementsByTagName_ReturnsEmpty_ForEmptyTagName()
    {
        var doc = new HtmlDocument();
        doc.AppendChild(doc.CreateElement("div"));

        Assert.Empty(doc.GetElementsByTagName(string.Empty));
    }

    [Fact]
    public void GetElementsByClassName_ReturnsSingleClassMatch()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        div.SetAttribute("class", "highlight");
        doc.AppendChild(div);

        var result = doc.GetElementsByClassName("highlight");

        Assert.Single(result);
        Assert.Same(div, result[0]);
    }

    [Fact]
    public void GetElementsByClassName_ReturnsElementsWithAllRequestedClasses()
    {
        var doc = new HtmlDocument();
        var divBoth = doc.CreateElement("div");
        divBoth.SetAttribute("class", "foo bar baz");
        var divOne = doc.CreateElement("div");
        divOne.SetAttribute("class", "foo");
        doc.AppendChild(divBoth);
        doc.AppendChild(divOne);

        var result = doc.GetElementsByClassName("foo bar");

        Assert.Single(result);
        Assert.Same(divBoth, result[0]);
    }

    [Fact]
    public void GetElementsByClassName_ReturnsEmpty_ForWhitespaceClassName()
    {
        var doc = new HtmlDocument();
        doc.AppendChild(doc.CreateElement("div"));

        Assert.Empty(doc.GetElementsByClassName("   "));
    }

    [Fact]
    public void GetElementsByClassName_IsCaseSensitive()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        div.SetAttribute("class", "Foo");
        doc.AppendChild(div);

        Assert.Empty(doc.GetElementsByClassName("foo"));
        Assert.Single(doc.GetElementsByClassName("Foo"));
    }

    [Fact]
    public void CreateElement_SetsOwnerDocument()
    {
        var doc = new HtmlDocument();
        var el = doc.CreateElement("div");

        Assert.Same(doc, el.OwnerDocument);
    }

    [Fact]
    public void CreateTextNode_SetsOwnerDocumentAndText()
    {
        var doc = new HtmlDocument();
        var text = doc.CreateTextNode("hello");

        Assert.Same(doc, text.OwnerDocument);
        Assert.Equal("hello", text.Text);
    }

    [Fact]
    public void CreateComment_SetsOwnerDocumentAndData()
    {
        var doc = new HtmlDocument();
        var comment = doc.CreateComment("my comment");

        Assert.Same(doc, comment.OwnerDocument);
        Assert.Equal("my comment", comment.Data);
    }

    [Fact]
    public void CreateDocumentType_SetsOwnerDocumentAndProperties()
    {
        var doc = new HtmlDocument();
        var doctype = doc.CreateDocumentType("html", "-//W3C//DTD HTML 4.01//EN", "http://www.w3.org/TR/html4/strict.dtd");

        Assert.Same(doc, doctype.OwnerDocument);
        Assert.Equal("html", doctype.Name);
        Assert.Equal("-//W3C//DTD HTML 4.01//EN", doctype.PublicId);
        Assert.Equal("http://www.w3.org/TR/html4/strict.dtd", doctype.SystemId);
    }

    [Fact]
    public void Clone_Shallow_CopiesDocumentWithNoChildren()
    {
        var doc = new HtmlDocument();
        doc.AppendChild(doc.CreateElement("html"));

        var clone = (HtmlDocument)doc.Clone(deep: false);

        Assert.Equal(0, clone.ChildCount);
    }

    [Fact]
    public void Clone_Deep_CopiesEntireTree()
    {
        var doc = new HtmlDocument();
        var html = doc.CreateElement("html");
        html.AppendChild(doc.CreateElement("head"));
        html.AppendChild(doc.CreateElement("body"));
        doc.AppendChild(html);

        var clone = (HtmlDocument)doc.Clone(deep: true);

        Assert.Equal(1, clone.ChildCount);
        Assert.NotNull(clone.DocumentElement);
        Assert.NotSame(doc.DocumentElement, clone.DocumentElement);
        Assert.Equal(2, clone.DocumentElement!.ChildCount);
    }

    [Fact]
    public void Clone_Deep_ClonesDoNotShareIdentity()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        doc.AppendChild(div);

        var clone = (HtmlDocument)doc.Clone(deep: true);

        Assert.NotSame(div, clone.DocumentElement);
    }

    [Fact]
    public void InnerText_AggregatesTextFromAllDescendants()
    {
        var doc = new HtmlDocument();
        var p = doc.CreateElement("p");
        p.AppendChild(doc.CreateTextNode("Hello"));
        doc.AppendChild(p);

        Assert.Equal("Hello", doc.InnerText);
    }

    [Fact]
    public void OuterHtml_EqualsInnerHtml_ForDocument()
    {
        var doc = new HtmlDocument();
        var div = doc.CreateElement("div");
        doc.AppendChild(div);

        Assert.Equal(doc.InnerHtml, doc.OuterHtml);
    }
}

// =============================================================================
// HtmlElement tests
// =============================================================================

public class HtmlElementTests
{
    [Fact]
    public void Constructor_NormalizesTagNameCase()
    {
        var el = new HtmlElement("DIV");

        Assert.Equal("DIV", el.TagName);
        Assert.Equal("div", el.LocalName);
    }

    [Fact]
    public void Constructor_NormalizesLowercaseInput()
    {
        var el = new HtmlElement("span");

        Assert.Equal("SPAN", el.TagName);
        Assert.Equal("span", el.LocalName);
    }

    [Fact]
    public void Constructor_Throws_ForNullTagName()
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement(null!));
    }

    [Fact]
    public void Constructor_Throws_ForEmptyTagName()
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement(string.Empty));
    }

    [Fact]
    public void NodeType_IsElement()
    {
        var el = new HtmlElement("p");

        Assert.Equal(HtmlNodeType.Element, el.NodeType);
    }

    [Fact]
    public void NodeName_EqualsTagName()
    {
        var el = new HtmlElement("article");

        Assert.Equal(el.TagName, el.NodeName);
    }

    [Fact]
    public void NodeValue_IsAlwaysNull()
    {
        var el = new HtmlElement("div");

        Assert.Null(el.NodeValue);
    }

    [Theory]
    [InlineData("br")]
    [InlineData("img")]
    [InlineData("input")]
    [InlineData("hr")]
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
    public void IsVoidElement_ReturnsTrue_ForVoidTags(string tagName)
    {
        var el = new HtmlElement(tagName);

        Assert.True(el.IsVoidElement);
    }

    [Theory]
    [InlineData("div")]
    [InlineData("span")]
    [InlineData("p")]
    [InlineData("section")]
    [InlineData("html")]
    public void IsVoidElement_ReturnsFalse_ForNonVoidTags(string tagName)
    {
        var el = new HtmlElement(tagName);

        Assert.False(el.IsVoidElement);
    }

    [Fact]
    public void IsVoidElement_IsCaseInsensitive()
    {
        Assert.True(new HtmlElement("BR").IsVoidElement);
        Assert.True(new HtmlElement("Br").IsVoidElement);
        Assert.True(new HtmlElement("br").IsVoidElement);
    }

    // -------------------------------------------------------------------------
    // Attribute manipulation
    // -------------------------------------------------------------------------

    [Fact]
    public void SetAttribute_And_GetAttribute_RoundTrip()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("data-value", "42");

        Assert.Equal("42", el.GetAttribute("data-value"));
    }

    [Fact]
    public void GetAttribute_ReturnsEmptyString_WhenNotPresent()
    {
        var el = new HtmlElement("div");

        Assert.Equal(string.Empty, el.GetAttribute("missing"));
    }

    [Fact]
    public void GetAttribute_IsCaseInsensitive()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("Title", "Hello");

        Assert.Equal("Hello", el.GetAttribute("title"));
        Assert.Equal("Hello", el.GetAttribute("TITLE"));
    }

    [Fact]
    public void SetAttribute_Throws_ForNullOrEmptyName()
    {
        var el = new HtmlElement("div");

        Assert.Throws<ArgumentException>(() => el.SetAttribute(null!, "v"));
        Assert.Throws<ArgumentException>(() => el.SetAttribute(string.Empty, "v"));
    }

    [Fact]
    public void SetAttribute_UpdatesExistingAttribute()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("class", "old");
        el.SetAttribute("class", "new");

        Assert.Equal("new", el.GetAttribute("class"));
        Assert.Equal(1, el.AttributeCount);
    }

    [Fact]
    public void HasAttribute_ReturnsTrueAfterSet()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("hidden", "");

        Assert.True(el.HasAttribute("hidden"));
    }

    [Fact]
    public void HasAttribute_ReturnsFalse_WhenNotPresent()
    {
        var el = new HtmlElement("div");

        Assert.False(el.HasAttribute("hidden"));
    }

    [Fact]
    public void RemoveAttribute_RemovesExistingAttribute()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("lang", "en");
        el.RemoveAttribute("lang");

        Assert.False(el.HasAttribute("lang"));
        Assert.Equal(string.Empty, el.GetAttribute("lang"));
    }

    [Fact]
    public void RemoveAttribute_IsNoOp_WhenNotPresent()
    {
        var el = new HtmlElement("div");
        el.RemoveAttribute("nonexistent");

        Assert.Equal(0, el.AttributeCount);
    }

    [Fact]
    public void RemoveAttribute_ClearsOwnerElementOnDetachedAttribute()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("id", "x");
        var attr = el.GetAttributeNode("id");
        Assert.NotNull(attr);

        el.RemoveAttribute("id");

        Assert.Null(attr!.OwnerElement);
    }

    [Fact]
    public void GetAttributeValue_ReturnsNull_WhenNotPresent()
    {
        var el = new HtmlElement("div");

        Assert.Null(el.GetAttributeValue("missing"));
    }

    [Fact]
    public void GetAttributeValue_ReturnsEmptyString_ForValuelessAttribute()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("disabled", string.Empty);

        Assert.Equal(string.Empty, el.GetAttributeValue("disabled"));
    }

    [Fact]
    public void GetAttributeNode_ReturnsAttributeObject()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("role", "button");
        var attr = el.GetAttributeNode("role");

        Assert.NotNull(attr);
        Assert.Equal("role", attr!.Name);
        Assert.Equal("button", attr.Value);
        Assert.Same(el, attr.OwnerElement);
    }

    [Fact]
    public void GetAttributeNode_ReturnsNull_WhenNotPresent()
    {
        var el = new HtmlElement("div");

        Assert.Null(el.GetAttributeNode("missing"));
    }

    // -------------------------------------------------------------------------
    // Id and ClassName shortcut properties
    // -------------------------------------------------------------------------

    [Fact]
    public void Id_GetterAndSetter_RoundTrip()
    {
        var el = new HtmlElement("div");
        el.Id = "main-content";

        Assert.Equal("main-content", el.Id);
        Assert.Equal("main-content", el.GetAttribute("id"));
    }

    [Fact]
    public void Id_ReturnsEmptyString_WhenNotSet()
    {
        var el = new HtmlElement("div");

        Assert.Equal(string.Empty, el.Id);
    }

    [Fact]
    public void ClassName_GetterAndSetter_RoundTrip()
    {
        var el = new HtmlElement("div");
        el.ClassName = "a b c";

        Assert.Equal("a b c", el.ClassName);
    }

    [Fact]
    public void ClassName_ReturnsEmptyString_WhenNotSet()
    {
        var el = new HtmlElement("div");

        Assert.Equal(string.Empty, el.ClassName);
    }

    [Fact]
    public void ClassList_SplitsClassNameByWhitespace()
    {
        var el = new HtmlElement("div");
        el.ClassName = "foo bar baz";

        Assert.Equal(["foo", "bar", "baz"], el.ClassList);
    }

    [Fact]
    public void ClassList_ReturnsEmptyArray_WhenNoClass()
    {
        var el = new HtmlElement("div");

        Assert.Empty(el.ClassList);
    }

    [Fact]
    public void ClassList_IgnoresExtraWhitespace()
    {
        var el = new HtmlElement("div");
        el.ClassName = "  alpha   beta  ";

        Assert.Equal(2, el.ClassList.Length);
        Assert.Contains("alpha", el.ClassList);
        Assert.Contains("beta", el.ClassList);
    }

    // -------------------------------------------------------------------------
    // Content properties
    // -------------------------------------------------------------------------

    [Fact]
    public void InnerHtml_ReturnsMarkupOfChildren()
    {
        var el = new HtmlElement("div");
        el.AppendChild(new HtmlElement("span"));

        Assert.Equal("<span></span>", el.InnerHtml);
    }

    [Fact]
    public void InnerHtml_IsEmpty_ForNewElement()
    {
        var el = new HtmlElement("p");

        Assert.Equal(string.Empty, el.InnerHtml);
    }

    [Fact]
    public void OuterHtml_IncludesOpeningAndClosingTags()
    {
        var el = new HtmlElement("section");

        Assert.Equal("<section></section>", el.OuterHtml);
    }

    [Fact]
    public void OuterHtml_ForVoidElement_HasNoClosingTag()
    {
        var el = new HtmlElement("br");

        Assert.Equal("<br>", el.OuterHtml);
    }

    [Fact]
    public void OuterHtml_IncludesAttributes()
    {
        var el = new HtmlElement("a");
        el.SetAttribute("href", "https://example.com");

        Assert.Equal("<a href=\"https://example.com\"></a>", el.OuterHtml);
    }

    [Fact]
    public void OuterHtml_AttributeWithEmptyValue_OmitsValuePart()
    {
        var el = new HtmlElement("input");
        el.SetAttribute("disabled", string.Empty);

        Assert.Contains("disabled", el.OuterHtml);
        Assert.DoesNotContain("disabled=\"\"", el.OuterHtml);
    }

    [Fact]
    public void InnerText_ReturnsTheTextAsHeld()
    {
        var el = new HtmlElement("p");
        el.AppendChild(new HtmlTextNode("Hello &amp; World"));

        Assert.Equal("Hello &amp; World", el.InnerText);
    }

    [Fact]
    public void InnerText_AggregatesNestedText()
    {
        var outer = new HtmlElement("div");
        var inner = new HtmlElement("span");
        inner.AppendChild(new HtmlTextNode("inner"));
        outer.AppendChild(new HtmlTextNode("outer"));
        outer.AppendChild(inner);

        Assert.Equal("outerinner", outer.InnerText);
    }

    [Fact]
    public void InnerText_ExcludesCommentContent()
    {
        var el = new HtmlElement("div");
        el.AppendChild(new HtmlComment("this is a comment"));
        el.AppendChild(new HtmlTextNode("visible"));

        Assert.Equal("visible", el.InnerText);
    }

    // -------------------------------------------------------------------------
    // Element-specific navigation
    // -------------------------------------------------------------------------

    [Fact]
    public void FirstElementChild_ReturnsFirstChildElement()
    {
        var parent = new HtmlElement("div");
        parent.AppendChild(new HtmlTextNode("text"));
        var child = new HtmlElement("span");
        parent.AppendChild(child);

        Assert.Same(child, parent.FirstElementChild);
    }

    [Fact]
    public void FirstElementChild_ReturnsNull_WhenNoElementChildren()
    {
        var parent = new HtmlElement("div");
        parent.AppendChild(new HtmlTextNode("text"));

        Assert.Null(parent.FirstElementChild);
    }

    [Fact]
    public void LastElementChild_ReturnsLastChildElement()
    {
        var parent = new HtmlElement("div");
        var first = new HtmlElement("span");
        var last = new HtmlElement("p");
        parent.AppendChild(first);
        parent.AppendChild(new HtmlTextNode("between"));
        parent.AppendChild(last);

        Assert.Same(last, parent.LastElementChild);
    }

    [Fact]
    public void LastElementChild_ReturnsNull_WhenNoElementChildren()
    {
        var parent = new HtmlElement("div");
        parent.AppendChild(new HtmlTextNode("text only"));

        Assert.Null(parent.LastElementChild);
    }

    [Fact]
    public void NextElementSibling_SkipsNonElementNodes()
    {
        var parent = new HtmlElement("div");
        var a = new HtmlElement("a");
        var b = new HtmlElement("b");
        parent.AppendChild(a);
        parent.AppendChild(new HtmlTextNode(" "));
        parent.AppendChild(new HtmlComment("c"));
        parent.AppendChild(b);

        Assert.Same(b, a.NextElementSibling);
    }

    [Fact]
    public void NextElementSibling_ReturnsNull_WhenNoFollowingElement()
    {
        var parent = new HtmlElement("div");
        var el = new HtmlElement("span");
        parent.AppendChild(el);
        parent.AppendChild(new HtmlTextNode("trailing text"));

        Assert.Null(el.NextElementSibling);
    }

    [Fact]
    public void PreviousElementSibling_SkipsNonElementNodes()
    {
        var parent = new HtmlElement("div");
        var a = new HtmlElement("a");
        var b = new HtmlElement("b");
        parent.AppendChild(a);
        parent.AppendChild(new HtmlTextNode(" "));
        parent.AppendChild(b);

        Assert.Same(a, b.PreviousElementSibling);
    }

    [Fact]
    public void PreviousElementSibling_ReturnsNull_WhenNoPrecedingElement()
    {
        var parent = new HtmlElement("div");
        parent.AppendChild(new HtmlTextNode("leading text"));
        var el = new HtmlElement("span");
        parent.AppendChild(el);

        Assert.Null(el.PreviousElementSibling);
    }

    [Fact]
    public void Children_EnumeratesOnlyElementChildren()
    {
        var parent = new HtmlElement("ul");
        var li1 = new HtmlElement("li");
        var li2 = new HtmlElement("li");
        parent.AppendChild(new HtmlTextNode("\n"));
        parent.AppendChild(li1);
        parent.AppendChild(new HtmlComment("separator"));
        parent.AppendChild(li2);
        parent.AppendChild(new HtmlTextNode("\n"));

        var children = parent.Children.ToList();

        Assert.Equal(2, children.Count);
        Assert.Same(li1, children[0]);
        Assert.Same(li2, children[1]);
    }

    [Fact]
    public void ChildElementCount_CountsOnlyElements()
    {
        var parent = new HtmlElement("div");
        parent.AppendChild(new HtmlElement("span"));
        parent.AppendChild(new HtmlTextNode("text"));
        parent.AppendChild(new HtmlElement("p"));

        Assert.Equal(2, parent.ChildElementCount);
    }

    [Fact]
    public void ParentElement_ReturnsParentWhenParentIsElement()
    {
        var parent = new HtmlElement("div");
        var child = new HtmlElement("span");
        parent.AppendChild(child);

        Assert.Same(parent, child.ParentElement);
    }

    [Fact]
    public void ParentElement_ReturnsNull_WhenParentIsDocument()
    {
        var doc = new HtmlDocument();
        var el = doc.CreateElement("html");
        doc.AppendChild(el);

        Assert.Null(el.ParentElement);
    }

    // -------------------------------------------------------------------------
    // Clone
    // -------------------------------------------------------------------------

    [Fact]
    public void Clone_Shallow_CopiesAttributesButNotChildren()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("id", "x");
        el.AppendChild(new HtmlElement("span"));

        var clone = (HtmlElement)el.Clone(deep: false);

        Assert.Equal("div", clone.LocalName);
        Assert.Equal("x", clone.GetAttribute("id"));
        Assert.Equal(0, clone.ChildCount);
    }

    [Fact]
    public void Clone_Deep_CopiesChildrenRecursively()
    {
        var el = new HtmlElement("ul");
        var li1 = new HtmlElement("li");
        li1.AppendChild(new HtmlTextNode("item 1"));
        var li2 = new HtmlElement("li");
        li2.AppendChild(new HtmlTextNode("item 2"));
        el.AppendChild(li1);
        el.AppendChild(li2);

        var clone = (HtmlElement)el.Clone(deep: true);

        Assert.Equal(2, clone.ChildCount);
        Assert.NotSame(li1, clone.FirstElementChild);
        Assert.Equal("item 1", clone.FirstElementChild!.InnerText);
    }

    [Fact]
    public void Clone_Deep_CloneHasNullParent()
    {
        var parent = new HtmlElement("div");
        var child = new HtmlElement("span");
        parent.AppendChild(child);

        var clone = parent.Clone(deep: true);

        Assert.Null(clone.ParentNode);
    }
}

// =============================================================================
// HtmlNode tree operation tests
// =============================================================================

public class HtmlNodeTreeTests
{
    private static HtmlDocument CreateDoc() => new();

    [Fact]
    public void AppendChild_AddsNodeAsLastChild()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var child1 = doc.CreateElement("span");
        var child2 = doc.CreateElement("p");
        parent.AppendChild(child1);
        parent.AppendChild(child2);

        Assert.Same(child1, parent.FirstChild);
        Assert.Same(child2, parent.LastChild);
        Assert.Equal(2, parent.ChildCount);
    }

    [Fact]
    public void AppendChild_ReturnsTheAppendedNode()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("span");

        var returned = parent.AppendChild(child);

        Assert.Same(child, returned);
    }

    [Fact]
    public void AppendChild_SetsParentNode()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("span");
        parent.AppendChild(child);

        Assert.Same(parent, child.ParentNode);
    }

    [Fact]
    public void AppendChild_SetsOwnerDocument()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        doc.AppendChild(parent);
        var detached = new HtmlElement("span");
        parent.AppendChild(detached);

        Assert.Same(doc, detached.OwnerDocument);
    }

    [Fact]
    public void AppendChild_ReparentsNodeFromExistingParent()
    {
        var doc = CreateDoc();
        var parentA = doc.CreateElement("div");
        var parentB = doc.CreateElement("section");
        var child = doc.CreateElement("span");
        parentA.AppendChild(child);
        parentB.AppendChild(child);

        Assert.Same(parentB, child.ParentNode);
        Assert.Equal(0, parentA.ChildCount);
        Assert.Equal(1, parentB.ChildCount);
    }

    [Fact]
    public void AppendChild_Throws_WhenChildIsNull()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");

        Assert.Throws<ArgumentNullException>(() => parent.AppendChild(null!));
    }

    [Fact]
    public void AppendChild_Throws_WhenInsertingNodeIntoItself()
    {
        var el = new HtmlElement("div");

        Assert.Throws<HtmlDomException>(() => el.AppendChild(el));
    }

    [Fact]
    public void AppendChild_Throws_WhenInsertingAncestor()
    {
        var grandparent = new HtmlElement("div");
        var parent = new HtmlElement("section");
        grandparent.AppendChild(parent);

        Assert.Throws<HtmlDomException>(() => parent.AppendChild(grandparent));
    }

    [Fact]
    public void PrependChild_ViaInsertBefore_AddsNodeAsFirstChild()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var existing = doc.CreateElement("span");
        var prepended = doc.CreateElement("p");
        parent.AppendChild(existing);
        parent.InsertBefore(prepended, existing);

        Assert.Same(prepended, parent.FirstChild);
        Assert.Same(existing, parent.LastChild);
        Assert.Equal(2, parent.ChildCount);
    }

    [Fact]
    public void InsertBefore_PlacesNodeBeforeReferenceChild()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("ul");
        var li1 = doc.CreateElement("li");
        var li2 = doc.CreateElement("li");
        var li3 = doc.CreateElement("li");
        parent.AppendChild(li1);
        parent.AppendChild(li3);
        parent.InsertBefore(li2, li3);

        var children = parent.ChildNodes.ToList();
        Assert.Equal(3, children.Count);
        Assert.Same(li1, children[0]);
        Assert.Same(li2, children[1]);
        Assert.Same(li3, children[2]);
    }

    [Fact]
    public void InsertBefore_WithNullReference_AppendsAtEnd()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var first = doc.CreateElement("span");
        var last = doc.CreateElement("p");
        parent.AppendChild(first);
        parent.InsertBefore(last, null);

        Assert.Same(last, parent.LastChild);
    }

    [Fact]
    public void InsertBefore_Throws_WhenReferenceIsNotChild()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var notAChild = doc.CreateElement("span");
        var newNode = doc.CreateElement("p");

        Assert.Throws<HtmlDomException>(() => parent.InsertBefore(newNode, notAChild));
    }

    [Fact]
    public void InsertAfter_ViaInsertBefore_PlacesNodeAfterReference()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var a = doc.CreateElement("a");
        var b = doc.CreateElement("b");
        var c = doc.CreateElement("c");
        parent.AppendChild(a);
        parent.AppendChild(c);
        // Insert b after a by using InsertBefore with a's next sibling
        parent.InsertBefore(b, a.NextSibling);

        var children = parent.ChildNodes.ToList();
        Assert.Same(a, children[0]);
        Assert.Same(b, children[1]);
        Assert.Same(c, children[2]);
    }

    [Fact]
    public void RemoveChild_DetachesChildFromParent()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("span");
        parent.AppendChild(child);
        parent.RemoveChild(child);

        Assert.Null(child.ParentNode);
        Assert.Equal(0, parent.ChildCount);
        Assert.Null(parent.FirstChild);
    }

    [Fact]
    public void RemoveChild_ReturnsRemovedNode()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("span");
        parent.AppendChild(child);

        var returned = parent.RemoveChild(child);

        Assert.Same(child, returned);
    }

    [Fact]
    public void RemoveChild_MaintainsSiblingLinks()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var a = doc.CreateElement("a");
        var b = doc.CreateElement("b");
        var c = doc.CreateElement("c");
        parent.AppendChild(a);
        parent.AppendChild(b);
        parent.AppendChild(c);
        parent.RemoveChild(b);

        Assert.Same(c, a.NextSibling);
        Assert.Same(a, c.PreviousSibling);
        Assert.Equal(2, parent.ChildCount);
    }

    [Fact]
    public void RemoveChild_Throws_WhenNotAChild()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var other = doc.CreateElement("span");

        Assert.Throws<HtmlDomException>(() => parent.RemoveChild(other));
    }

    [Fact]
    public void RemoveChild_Throws_WhenChildIsNull()
    {
        var parent = new HtmlElement("div");

        Assert.Throws<ArgumentNullException>(() => parent.RemoveChild(null!));
    }

    [Fact]
    public void ReplaceChild_SubstitutesNodeInPlace()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var original = doc.CreateElement("span");
        var replacement = doc.CreateElement("p");
        parent.AppendChild(original);
        parent.ReplaceChild(replacement, original);

        Assert.Same(replacement, parent.FirstChild);
        Assert.Null(original.ParentNode);
        Assert.Equal(1, parent.ChildCount);
    }

    [Fact]
    public void ReplaceChild_ReturnsOldChild()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("div");
        var original = doc.CreateElement("span");
        var replacement = doc.CreateElement("p");
        parent.AppendChild(original);

        var returned = parent.ReplaceChild(replacement, original);

        Assert.Same(original, returned);
    }

    [Fact]
    public void ReplaceChild_MaintainsOrderWithSiblings()
    {
        var doc = CreateDoc();
        var parent = doc.CreateElement("ul");
        var li1 = doc.CreateElement("li");
        var li2 = doc.CreateElement("li");
        var li3 = doc.CreateElement("li");
        var newLi2 = doc.CreateElement("li");
        parent.AppendChild(li1);
        parent.AppendChild(li2);
        parent.AppendChild(li3);
        parent.ReplaceChild(newLi2, li2);

        var children = parent.ChildNodes.ToList();
        Assert.Same(li1, children[0]);
        Assert.Same(newLi2, children[1]);
        Assert.Same(li3, children[2]);
    }

    [Fact]
    public void ReplaceChild_Throws_WhenOldChildIsNull()
    {
        var parent = new HtmlElement("div");
        var newChild = new HtmlElement("span");

        Assert.Throws<ArgumentNullException>(() => parent.ReplaceChild(newChild, null!));
    }

    [Fact]
    public void ReplaceChild_Throws_WhenNewChildIsNull()
    {
        var parent = new HtmlElement("div");
        var old = new HtmlElement("span");
        parent.AppendChild(old);

        Assert.Throws<ArgumentNullException>(() => parent.ReplaceChild(null!, old));
    }

    [Fact]
    public void ParentNode_IsNull_ForDetachedNode()
    {
        var el = new HtmlElement("div");

        Assert.Null(el.ParentNode);
    }

    [Fact]
    public void ChildNodes_EnumeratesAllChildrenInOrder()
    {
        var parent = new HtmlElement("div");
        var text = new HtmlTextNode("text");
        var span = new HtmlElement("span");
        var comment = new HtmlComment("c");
        parent.AppendChild(text);
        parent.AppendChild(span);
        parent.AppendChild(comment);

        var children = parent.ChildNodes.ToList();

        Assert.Equal(3, children.Count);
        Assert.Same(text, children[0]);
        Assert.Same(span, children[1]);
        Assert.Same(comment, children[2]);
    }

    [Fact]
    public void FirstChild_And_LastChild_TrackMutations()
    {
        var parent = new HtmlElement("div");
        var a = new HtmlElement("a");
        var b = new HtmlElement("b");
        parent.AppendChild(a);
        parent.AppendChild(b);

        Assert.Same(a, parent.FirstChild);
        Assert.Same(b, parent.LastChild);

        parent.RemoveChild(a);

        Assert.Same(b, parent.FirstChild);
        Assert.Same(b, parent.LastChild);
    }

    [Fact]
    public void NextSibling_And_PreviousSibling_AreLinked()
    {
        var parent = new HtmlElement("div");
        var a = new HtmlElement("a");
        var b = new HtmlElement("b");
        var c = new HtmlElement("c");
        parent.AppendChild(a);
        parent.AppendChild(b);
        parent.AppendChild(c);

        Assert.Same(b, a.NextSibling);
        Assert.Same(c, b.NextSibling);
        Assert.Null(c.NextSibling);

        Assert.Same(b, c.PreviousSibling);
        Assert.Same(a, b.PreviousSibling);
        Assert.Null(a.PreviousSibling);
    }

    [Fact]
    public void OwnerDocument_PropagatesWhenChildAdopted()
    {
        var doc = new HtmlDocument();
        var parent = doc.CreateElement("div");
        doc.AppendChild(parent);

        var orphan = new HtmlElement("span");
        parent.AppendChild(orphan);

        Assert.Same(doc, orphan.OwnerDocument);
    }

    [Fact]
    public void OwnerDocument_PropagatesDeepOnAdoption()
    {
        var doc = new HtmlDocument();
        var root = doc.CreateElement("div");
        doc.AppendChild(root);

        var outer = new HtmlElement("section");
        var inner = new HtmlElement("p");
        outer.AppendChild(inner);
        root.AppendChild(outer);

        Assert.Same(doc, outer.OwnerDocument);
        Assert.Same(doc, inner.OwnerDocument);
    }

    [Fact]
    public void Descendants_EnumeratesInDocumentOrder()
    {
        var root = new HtmlElement("div");
        var a = new HtmlElement("a");
        var b = new HtmlElement("b");
        var c = new HtmlElement("c");
        var d = new HtmlElement("d");
        // tree: root -> [a -> [b], c -> [d]]
        a.AppendChild(b);
        c.AppendChild(d);
        root.AppendChild(a);
        root.AppendChild(c);

        var descendants = root.Descendants().ToList();

        Assert.Equal(4, descendants.Count);
        Assert.Same(a, descendants[0]);
        Assert.Same(b, descendants[1]);
        Assert.Same(c, descendants[2]);
        Assert.Same(d, descendants[3]);
    }

    [Fact]
    public void Descendants_IsEmpty_ForLeafNode()
    {
        var el = new HtmlElement("br");

        Assert.Empty(el.Descendants());
    }

    [Fact]
    public void DescendantElements_FiltersOutNonElementNodes()
    {
        var root = new HtmlElement("div");
        root.AppendChild(new HtmlTextNode("text"));
        var span = new HtmlElement("span");
        root.AppendChild(span);
        root.AppendChild(new HtmlComment("comment"));
        var p = new HtmlElement("p");
        span.AppendChild(p);

        var elements = root.DescendantElements().ToList();

        Assert.Equal(2, elements.Count);
        Assert.Same(span, elements[0]);
        Assert.Same(p, elements[1]);
    }
}

// =============================================================================
// HtmlTextNode tests
// =============================================================================

public class HtmlTextNodeTests
{
    [Fact]
    public void Constructor_SetsTextProperty()
    {
        var node = new HtmlTextNode("hello world");

        Assert.Equal("hello world", node.Text);
    }

    [Fact]
    public void Constructor_DefaultIsEmptyString()
    {
        var node = new HtmlTextNode();

        Assert.Equal(string.Empty, node.Text);
    }

    [Fact]
    public void NodeType_IsText()
    {
        var node = new HtmlTextNode("x");

        Assert.Equal(HtmlNodeType.Text, node.NodeType);
    }

    [Fact]
    public void NodeName_IsHashText()
    {
        var node = new HtmlTextNode("x");

        Assert.Equal("#text", node.NodeName);
    }

    [Fact]
    public void NodeValue_MapsToText()
    {
        var node = new HtmlTextNode("original");
        node.NodeValue = "updated";

        Assert.Equal("updated", node.Text);
        Assert.Equal("updated", node.NodeValue);
    }

    [Fact]
    public void NodeValue_SetNull_SetsEmptyString()
    {
        var node = new HtmlTextNode("content");
        node.NodeValue = null;

        Assert.Equal(string.Empty, node.Text);
    }

    [Fact]
    public void Text_SetterUpdatesValue()
    {
        var node = new HtmlTextNode("old");
        node.Text = "new";

        Assert.Equal("new", node.Text);
    }

    [Fact]
    public void InnerText_ReturnsTheTextAsHeld()
    {
        var node = new HtmlTextNode("&lt;Hello&gt;");

        Assert.Equal("&lt;Hello&gt;", node.InnerText);
    }

    [Fact]
    public void InnerText_ReturnsPlainText_WhenNoEntities()
    {
        var node = new HtmlTextNode("plain text");

        Assert.Equal("plain text", node.InnerText);
    }

    [Fact]
    public void OuterHtml_EscapesTheText()
    {
        var node = new HtmlTextNode("raw &amp; text");

        Assert.Equal("raw &amp;amp; text", node.OuterHtml);
    }

    [Fact]
    public void InnerHtml_EqualsRawText()
    {
        var node = new HtmlTextNode("content");

        Assert.Equal("content", node.InnerHtml);
    }

    [Fact]
    public void Clone_ProducesIndependentCopy()
    {
        var original = new HtmlTextNode("original text");
        var clone = (HtmlTextNode)original.Clone();

        Assert.Equal("original text", clone.Text);
        clone.Text = "modified";
        Assert.Equal("original text", original.Text);
    }

    [Fact]
    public void Clone_WithDeepFalse_BehavesSameAsDeep()
    {
        var node = new HtmlTextNode("text");
        var shallowClone = (HtmlTextNode)node.Clone(deep: false);
        var deepClone = (HtmlTextNode)node.Clone(deep: true);

        Assert.Equal(node.Text, shallowClone.Text);
        Assert.Equal(node.Text, deepClone.Text);
    }

    [Fact]
    public void Clone_DoesNotCopyParent()
    {
        var parent = new HtmlElement("div");
        var text = new HtmlTextNode("text");
        parent.AppendChild(text);

        var clone = text.Clone();

        Assert.Null(clone.ParentNode);
    }

    [Fact]
    public void ToString_ReturnsRawText()
    {
        var node = new HtmlTextNode("sample");

        Assert.Equal("sample", node.ToString());
    }
}

// =============================================================================
// HtmlComment tests
// =============================================================================

public class HtmlCommentTests
{
    [Fact]
    public void Constructor_SetsDataProperty()
    {
        var comment = new HtmlComment(" this is a comment ");

        Assert.Equal(" this is a comment ", comment.Data);
    }

    [Fact]
    public void Constructor_DefaultIsEmptyString()
    {
        var comment = new HtmlComment();

        Assert.Equal(string.Empty, comment.Data);
    }

    [Fact]
    public void NodeType_IsComment()
    {
        var comment = new HtmlComment("data");

        Assert.Equal(HtmlNodeType.Comment, comment.NodeType);
    }

    [Fact]
    public void NodeName_IsHashComment()
    {
        var comment = new HtmlComment("data");

        Assert.Equal("#comment", comment.NodeName);
    }

    [Fact]
    public void NodeValue_MapsToData()
    {
        var comment = new HtmlComment("original");
        comment.NodeValue = "updated";

        Assert.Equal("updated", comment.Data);
        Assert.Equal("updated", comment.NodeValue);
    }

    [Fact]
    public void NodeValue_SetNull_SetsEmptyString()
    {
        var comment = new HtmlComment("content");
        comment.NodeValue = null;

        Assert.Equal(string.Empty, comment.Data);
    }

    [Fact]
    public void Data_SetterUpdatesValue()
    {
        var comment = new HtmlComment("old");
        comment.Data = "new content";

        Assert.Equal("new content", comment.Data);
    }

    [Fact]
    public void OuterHtml_WrapsDataWithCommentDelimiters()
    {
        var comment = new HtmlComment(" hello ");

        Assert.Equal("<!-- hello -->", comment.OuterHtml);
    }

    [Fact]
    public void OuterHtml_EmptyData_ProducesMinimalComment()
    {
        var comment = new HtmlComment();

        Assert.Equal("<!---->", comment.OuterHtml);
    }

    [Fact]
    public void InnerText_IsAlwaysEmpty()
    {
        var comment = new HtmlComment("visible text?");

        Assert.Equal(string.Empty, comment.InnerText);
    }

    [Fact]
    public void InnerHtml_IsAlwaysEmpty()
    {
        var comment = new HtmlComment("data");

        Assert.Equal(string.Empty, comment.InnerHtml);
    }

    [Fact]
    public void Clone_ProducesIndependentCopy()
    {
        var original = new HtmlComment("original data");
        var clone = (HtmlComment)original.Clone();

        Assert.Equal("original data", clone.Data);
        clone.Data = "modified";
        Assert.Equal("original data", original.Data);
    }

    [Fact]
    public void Clone_DoesNotCopyParent()
    {
        var parent = new HtmlElement("div");
        var comment = new HtmlComment("test");
        parent.AppendChild(comment);

        var clone = comment.Clone();

        Assert.Null(clone.ParentNode);
    }

    [Fact]
    public void ToString_ReturnsOuterHtml()
    {
        var comment = new HtmlComment("note");

        Assert.Equal("<!--note-->", comment.ToString());
    }
}

// =============================================================================
// HtmlAttribute tests
// =============================================================================

public class HtmlAttributeTests
{
    [Fact]
    public void Constructor_SetsNameAndValue()
    {
        var attr = new HtmlAttribute("href", "https://example.com");

        Assert.Equal("href", attr.Name);
        Assert.Equal("https://example.com", attr.Value);
    }

    [Fact]
    public void Constructor_DefaultValueIsEmptyString()
    {
        var attr = new HtmlAttribute("disabled");

        Assert.Equal(string.Empty, attr.Value);
    }

    [Fact]
    public void Constructor_Throws_ForNullName()
    {
        Assert.Throws<ArgumentException>(() => new HtmlAttribute(null!));
    }

    [Fact]
    public void Constructor_Throws_ForEmptyName()
    {
        Assert.Throws<ArgumentException>(() => new HtmlAttribute(string.Empty));
    }

    [Fact]
    public void Value_IsMutable()
    {
        var attr = new HtmlAttribute("class", "initial");
        attr.Value = "updated";

        Assert.Equal("updated", attr.Value);
    }

    [Fact]
    public void OwnerElement_IsNullWhenDetached()
    {
        var attr = new HtmlAttribute("id", "x");

        Assert.Null(attr.OwnerElement);
    }

    [Fact]
    public void OwnerElement_IsSetWhenAttributeAddedToElement()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("id", "myId");
        var attr = el.GetAttributeNode("id");

        Assert.NotNull(attr);
        Assert.Same(el, attr!.OwnerElement);
    }

    [Fact]
    public void OwnerElement_BecomesNullAfterRemoval()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("class", "c");
        var attr = el.GetAttributeNode("class")!;
        el.RemoveAttribute("class");

        Assert.Null(attr.OwnerElement);
    }

    [Fact]
    public void Name_IsPreservedExactly()
    {
        var attr = new HtmlAttribute("data-MyKey", "value");

        Assert.Equal("data-MyKey", attr.Name);
    }

    [Fact]
    public void ToString_ReturnsNameEqualsValueFormat()
    {
        var attr = new HtmlAttribute("lang", "en");

        Assert.Equal("lang=\"en\"", attr.ToString());
    }

    [Fact]
    public void Attributes_Enumeration_ReflectsAllSetAttributes()
    {
        var el = new HtmlElement("div");
        el.SetAttribute("id", "x");
        el.SetAttribute("class", "y");
        el.SetAttribute("data-value", "z");

        var names = el.Attributes.Select(a => a.Name).ToHashSet();

        Assert.Contains("id", names);
        Assert.Contains("class", names);
        Assert.Contains("data-value", names);
        Assert.Equal(3, el.AttributeCount);
    }
}

// =============================================================================
// HtmlDocumentType tests
// =============================================================================

public class HtmlDocumentTypeTests
{
    [Fact]
    public void Constructor_SetsAllProperties()
    {
        var doctype = new HtmlDocumentType("html", "-//W3C//DTD HTML 4.01//EN", "http://www.w3.org/TR/html4/strict.dtd");

        Assert.Equal("html", doctype.Name);
        Assert.Equal("-//W3C//DTD HTML 4.01//EN", doctype.PublicId);
        Assert.Equal("http://www.w3.org/TR/html4/strict.dtd", doctype.SystemId);
    }

    [Fact]
    public void Constructor_DefaultsToHtml5Doctype()
    {
        var doctype = new HtmlDocumentType();

        Assert.Equal("html", doctype.Name);
        Assert.Equal(string.Empty, doctype.PublicId);
        Assert.Equal(string.Empty, doctype.SystemId);
    }

    [Fact]
    public void NodeType_IsDocumentType()
    {
        var doctype = new HtmlDocumentType();

        Assert.Equal(HtmlNodeType.DocumentType, doctype.NodeType);
    }

    [Fact]
    public void NodeName_ReturnsName()
    {
        var doctype = new HtmlDocumentType("html");

        Assert.Equal("html", doctype.NodeName);
    }

    [Fact]
    public void NodeValue_IsAlwaysNull()
    {
        var doctype = new HtmlDocumentType("html");

        Assert.Null(doctype.NodeValue);
    }

    [Fact]
    public void OuterHtml_Html5Format_WhenNoPublicOrSystemId()
    {
        var doctype = new HtmlDocumentType("html");

        Assert.Equal("<!DOCTYPE html>", doctype.OuterHtml);
    }

    [Fact]
    public void OuterHtml_IncludesPublicAndSystemId_WhenBothPresent()
    {
        var doctype = new HtmlDocumentType("html", "-//W3C//DTD HTML 4.01//EN", "http://www.w3.org/TR/html4/strict.dtd");

        Assert.Equal(
            "<!DOCTYPE html PUBLIC \"-//W3C//DTD HTML 4.01//EN\" \"http://www.w3.org/TR/html4/strict.dtd\">",
            doctype.OuterHtml
        );
    }

    [Fact]
    public void OuterHtml_IncludesOnlyPublicId_WhenSystemIdIsEmpty()
    {
        var doctype = new HtmlDocumentType("html", "-//W3C//DTD HTML 4.01//EN", string.Empty);

        Assert.Equal("<!DOCTYPE html PUBLIC \"-//W3C//DTD HTML 4.01//EN\">", doctype.OuterHtml);
    }

    [Fact]
    public void OuterHtml_IncludesOnlySystemId_WhenPublicIdIsEmpty()
    {
        var doctype = new HtmlDocumentType("html", string.Empty, "http://www.w3.org/TR/html4/strict.dtd");

        Assert.Equal("<!DOCTYPE html SYSTEM \"http://www.w3.org/TR/html4/strict.dtd\">", doctype.OuterHtml);
    }

    [Fact]
    public void InnerText_IsAlwaysEmpty()
    {
        var doctype = new HtmlDocumentType("html");

        Assert.Equal(string.Empty, doctype.InnerText);
    }

    [Fact]
    public void InnerHtml_IsAlwaysEmpty()
    {
        var doctype = new HtmlDocumentType("html");

        Assert.Equal(string.Empty, doctype.InnerHtml);
    }

    [Fact]
    public void Clone_ProducesIndependentCopy()
    {
        var original = new HtmlDocumentType("html", "pub", "sys");
        var clone = (HtmlDocumentType)original.Clone();

        Assert.Equal("html", clone.Name);
        Assert.Equal("pub", clone.PublicId);
        Assert.Equal("sys", clone.SystemId);
        Assert.NotSame(original, clone);
    }

    [Fact]
    public void DocumentType_IsAccessibleViaDocument()
    {
        var doc = new HtmlDocument();
        var doctype = doc.CreateDocumentType("html");
        doc.AppendChild(doctype);

        Assert.Same(doctype, doc.DocumentType);
    }

    [Fact]
    public void ToString_ReturnsOuterHtml()
    {
        var doctype = new HtmlDocumentType("html");

        Assert.Equal("<!DOCTYPE html>", doctype.ToString());
    }
}
