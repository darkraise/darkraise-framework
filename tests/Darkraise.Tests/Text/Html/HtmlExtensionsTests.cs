using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Extensions;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

/// <summary>
/// Shared factory helpers used across all test classes in this file.
/// Keeps individual test methods short and focused on behaviour.
/// </summary>
internal static class HtmlFixture
{
    /// <summary>Creates a bare <see cref="HtmlElement"/> with no document owner.</summary>
    internal static HtmlElement El(string tag) => new(tag);

    /// <summary>Creates an <see cref="HtmlElement"/> owned by a fresh document.</summary>
    internal static HtmlElement DocEl(string tag)
    {
        var doc = new HtmlDocument();
        return doc.CreateElement(tag);
    }

    /// <summary>Parses a full HTML document string.</summary>
    internal static HtmlDocument Parse(string html) => HtmlParser.Parse(html);

    /// <summary>
    /// Builds a simple three-level tree and returns a tuple of every node for
    /// easy destructuring in test methods.
    ///
    ///   root
    ///     parent (div)
    ///       child1 (span)
    ///       child2 (span)
    /// </summary>
    internal static (HtmlElement root, HtmlElement parent, HtmlElement child1, HtmlElement child2) BuildTree()
    {
        var root = El("div");
        var parent = El("div");
        var child1 = El("span");
        var child2 = El("span");

        root.AppendChild(parent);
        parent.AppendChild(child1);
        parent.AppendChild(child2);

        return (root, parent, child1, child2);
    }
}

// ===========================================================================
// 1. HtmlNodeExtensions
// ===========================================================================

public sealed class HtmlNodeExtensionsAncestorsTests
{
    [Fact]
    public void Ancestors_ReturnsParentChainInRootDirection()
    {
        var (root, parent, child1, _) = HtmlFixture.BuildTree();

        var ancestors = child1.Ancestors().ToList();

        Assert.Equal(2, ancestors.Count);
        Assert.Same(parent, ancestors[0]);
        Assert.Same(root, ancestors[1]);
    }

    [Fact]
    public void Ancestors_ReturnsEmptySequence_WhenNodeHasNoParent()
    {
        var detached = HtmlFixture.El("p");

        Assert.Empty(detached.Ancestors());
    }

    [Fact]
    public void Ancestors_ExcludesNonElementParents()
    {
        // HtmlNodeExtensions.Ancestors() filters to HtmlElement ancestors only.
        // The instance method HtmlNode.Ancestors() returns all ancestor nodes.
        // Calling via explicit static extension invocation targets the filtered overload.
        var doc = HtmlParser.Parse("<html><body><p>text</p></body></html>");
        var p = doc.GetElementsByTagName("p").First();

        var ancestors = HtmlNodeExtensions.Ancestors(p).ToList();

        Assert.All(ancestors, a => Assert.IsType<HtmlElement>(a));
    }

    [Fact]
    public void Ancestors_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        // HtmlNode has its own instance Ancestors() method which takes precedence
        // over the extension when called via normal dispatch. Calling the extension
        // directly ensures the null guard in the extension is exercised.
        Assert.Throws<ArgumentNullException>(() => HtmlNodeExtensions.Ancestors(null!).ToList());
    }
}

public sealed class HtmlNodeExtensionsAncestorsAndSelfTests
{
    [Fact]
    public void AncestorsAndSelf_FirstElementIsSelf()
    {
        var (_, _, child1, _) = HtmlFixture.BuildTree();

        var sequence = child1.AncestorsAndSelf().ToList();

        Assert.Same(child1, sequence[0]);
    }

    [Fact]
    public void AncestorsAndSelf_IncludesAllAncestors()
    {
        var (root, parent, child1, _) = HtmlFixture.BuildTree();

        var sequence = child1.AncestorsAndSelf().ToList();

        Assert.Equal(3, sequence.Count);
        Assert.Same(child1, sequence[0]);
        Assert.Same(parent, sequence[1]);
        Assert.Same(root, sequence[2]);
    }

    [Fact]
    public void AncestorsAndSelf_DetachedNode_ReturnsSingleSelf()
    {
        var node = HtmlFixture.El("p");

        var sequence = node.AncestorsAndSelf().ToList();

        Assert.Single(sequence);
        Assert.Same(node, sequence[0]);
    }

    [Fact]
    public void AncestorsAndSelf_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.AncestorsAndSelf().ToList());
    }
}

public sealed class HtmlNodeExtensionsElementsTests
{
    [Fact]
    public void Elements_ReturnsOnlyDirectElementChildren()
    {
        var parent = HtmlFixture.El("div");
        var spanA = HtmlFixture.El("span");
        var spanB = HtmlFixture.El("span");
        var text = new HtmlTextNode("hello");

        parent.AppendChild(text);
        parent.AppendChild(spanA);
        parent.AppendChild(spanB);

        var result = parent.Elements().ToList();

        Assert.Equal(2, result.Count);
        Assert.Same(spanA, result[0]);
        Assert.Same(spanB, result[1]);
    }

    [Fact]
    public void Elements_DoesNotReturnDeepDescendants()
    {
        var root = HtmlFixture.El("div");
        var child = HtmlFixture.El("p");
        var grandchild = HtmlFixture.El("span");
        child.AppendChild(grandchild);
        root.AppendChild(child);

        var result = root.Elements().ToList();

        Assert.Single(result);
        Assert.Same(child, result[0]);
    }

    [Fact]
    public void Elements_EmptyParent_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("div").Elements());
    }

    [Fact]
    public void Elements_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.Elements().ToList());
    }

    [Fact]
    public void Elements_TagName_ReturnsMatchingDirectChildren()
    {
        var parent = HtmlFixture.El("div");
        var span = HtmlFixture.El("span");
        var p = HtmlFixture.El("p");
        parent.AppendChild(span);
        parent.AppendChild(p);

        var result = parent.Elements("span").ToList();

        Assert.Single(result);
        Assert.Same(span, result[0]);
    }

    [Fact]
    public void Elements_TagName_IsCaseInsensitive()
    {
        var parent = HtmlFixture.El("div");
        parent.AppendChild(HtmlFixture.El("SPAN"));

        var result = parent.Elements("span").ToList();

        Assert.Single(result);
    }

    [Fact]
    public void Elements_TagName_NoMatch_ReturnsEmpty()
    {
        var parent = HtmlFixture.El("div");
        parent.AppendChild(HtmlFixture.El("p"));

        Assert.Empty(parent.Elements("span"));
    }

    [Fact]
    public void Elements_TagName_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.Elements("span").ToList());
    }

    [Fact]
    public void Elements_TagName_ThrowsArgumentNullException_WhenTagNameIsNull()
    {
        HtmlNode node = HtmlFixture.El("div");
        Assert.Throws<ArgumentNullException>(() => node.Elements(null!).ToList());
    }
}

public sealed class HtmlNodeExtensionsDescendantsTests
{
    [Fact]
    public void Descendants_ReturnsAllDescendantsInDocumentOrder()
    {
        var doc = HtmlParser.Parse("<div><p><span>a</span></p><em>b</em></div>");
        var div = doc.GetElementsByTagName("div").First();

        var descendants = div.Descendants().ToList();

        // p, span, text("a"), em, text("b") — exact count depends on parser text nodes
        Assert.Contains(descendants, n => n is HtmlElement e && e.LocalName == "p");
        Assert.Contains(descendants, n => n is HtmlElement e && e.LocalName == "span");
        Assert.Contains(descendants, n => n is HtmlElement e && e.LocalName == "em");
    }

    [Fact]
    public void Descendants_LeafNode_ReturnsEmpty()
    {
        var leaf = HtmlFixture.El("br");
        Assert.Empty(leaf.Descendants());
    }

    [Fact]
    public void Descendants_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        // HtmlNode has its own instance Descendants() method that takes precedence
        // over the extension when called via normal dispatch. The extension guard
        // is exercised via direct static call.
        Assert.Throws<ArgumentNullException>(() => HtmlNodeExtensions.Descendants(null!).ToList());
    }

    [Fact]
    public void DescendantsAndSelf_FirstItemIsSelf()
    {
        var (_, parent, _, _) = HtmlFixture.BuildTree();

        var sequence = parent.DescendantsAndSelf().ToList();

        Assert.Same(parent, sequence[0]);
    }

    [Fact]
    public void DescendantsAndSelf_IncludesSelfAndAllDescendants()
    {
        var (_, parent, child1, child2) = HtmlFixture.BuildTree();

        var sequence = parent.DescendantsAndSelf().ToList();

        Assert.Contains(parent, sequence);
        Assert.Contains(child1, sequence);
        Assert.Contains(child2, sequence);
    }

    [Fact]
    public void DescendantsAndSelf_DetachedLeaf_ReturnsSelf()
    {
        var leaf = HtmlFixture.El("br");

        var result = leaf.DescendantsAndSelf().ToList();

        Assert.Single(result);
        Assert.Same(leaf, result[0]);
    }

    [Fact]
    public void DescendantsAndSelf_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.DescendantsAndSelf().ToList());
    }

    [Fact]
    public void DescendantElements_ReturnsOnlyElementNodes()
    {
        var parent = HtmlFixture.El("div");
        var span = HtmlFixture.El("span");
        var text = new HtmlTextNode("hi");
        parent.AppendChild(text);
        parent.AppendChild(span);

        var result = parent.DescendantElements().ToList();

        Assert.Single(result);
        Assert.Same(span, result[0]);
    }

    [Fact]
    public void DescendantElements_TagName_FiltersCorrectly()
    {
        var doc = HtmlParser.Parse("<div><span>a</span><p><span>b</span></p></div>");
        var div = doc.GetElementsByTagName("div").First();

        var spans = div.DescendantElements("span").ToList();

        Assert.Equal(2, spans.Count);
        Assert.All(spans, e => Assert.Equal("span", e.LocalName));
    }

    [Fact]
    public void DescendantElements_TagName_IsCaseInsensitive()
    {
        var doc = HtmlParser.Parse("<div><SPAN>text</SPAN></div>");
        var div = doc.GetElementsByTagName("div").First();

        var result = div.DescendantElements("span").ToList();

        Assert.Single(result);
    }

    [Fact]
    public void DescendantElements_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        // HtmlNode has its own instance DescendantElements() method that takes
        // precedence over the extension. Exercise the extension guard directly.
        Assert.Throws<ArgumentNullException>(() => HtmlNodeExtensions.DescendantElements(null!).ToList());
    }

    [Fact]
    public void DescendantElements_TagName_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.DescendantElements("span").ToList());
    }

    [Fact]
    public void DescendantElements_TagName_ThrowsArgumentNullException_WhenTagNameIsNull()
    {
        HtmlNode node = HtmlFixture.El("div");
        Assert.Throws<ArgumentNullException>(() => node.DescendantElements(null!).ToList());
    }
}

public sealed class HtmlNodeExtensionsSiblingTests
{
    [Fact]
    public void FollowingSiblings_ReturnsNodesAfterSelfInDocumentOrder()
    {
        var parent = HtmlFixture.El("ul");
        var li1 = HtmlFixture.El("li");
        var li2 = HtmlFixture.El("li");
        var li3 = HtmlFixture.El("li");
        parent.AppendChild(li1);
        parent.AppendChild(li2);
        parent.AppendChild(li3);

        var following = li1.FollowingSiblings().ToList();

        Assert.Equal(2, following.Count);
        Assert.Same(li2, following[0]);
        Assert.Same(li3, following[1]);
    }

    [Fact]
    public void FollowingSiblings_LastSibling_ReturnsEmpty()
    {
        var parent = HtmlFixture.El("ul");
        var li = HtmlFixture.El("li");
        parent.AppendChild(li);

        Assert.Empty(li.FollowingSiblings());
    }

    [Fact]
    public void FollowingSiblings_DetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("li").FollowingSiblings());
    }

    [Fact]
    public void FollowingSiblings_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.FollowingSiblings().ToList());
    }

    [Fact]
    public void PrecedingSiblings_ReturnsNodesBeforeSelfNearestFirst()
    {
        var parent = HtmlFixture.El("ul");
        var li1 = HtmlFixture.El("li");
        var li2 = HtmlFixture.El("li");
        var li3 = HtmlFixture.El("li");
        parent.AppendChild(li1);
        parent.AppendChild(li2);
        parent.AppendChild(li3);

        var preceding = li3.PrecedingSiblings().ToList();

        Assert.Equal(2, preceding.Count);
        // nearest first: li2 before li1
        Assert.Same(li2, preceding[0]);
        Assert.Same(li1, preceding[1]);
    }

    [Fact]
    public void PrecedingSiblings_FirstSibling_ReturnsEmpty()
    {
        var parent = HtmlFixture.El("ul");
        var li = HtmlFixture.El("li");
        parent.AppendChild(li);

        Assert.Empty(li.PrecedingSiblings());
    }

    [Fact]
    public void PrecedingSiblings_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.PrecedingSiblings().ToList());
    }

    [Fact]
    public void NodesAfterSelf_EquivalentToFollowingSiblings()
    {
        var parent = HtmlFixture.El("div");
        var a = HtmlFixture.El("span");
        var b = HtmlFixture.El("em");
        var c = HtmlFixture.El("p");
        parent.AppendChild(a);
        parent.AppendChild(b);
        parent.AppendChild(c);

        var afterSelf = a.NodesAfterSelf().ToList();
        var following = a.FollowingSiblings().ToList();

        Assert.Equal(following.Count, afterSelf.Count);
        for (var i = 0; i < following.Count; i++)
        {
            Assert.Same(following[i], afterSelf[i]);
        }
    }

    [Fact]
    public void NodesAfterSelf_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.NodesAfterSelf().ToList());
    }

    [Fact]
    public void NodesBeforeSelf_ReturnsNodesInDocumentOrder()
    {
        var parent = HtmlFixture.El("div");
        var a = HtmlFixture.El("span");
        var b = HtmlFixture.El("em");
        var c = HtmlFixture.El("p");
        parent.AppendChild(a);
        parent.AppendChild(b);
        parent.AppendChild(c);

        // c is last; nodes before it should be [a, b] in document order
        var before = c.NodesBeforeSelf().ToList();

        Assert.Equal(2, before.Count);
        Assert.Same(a, before[0]);
        Assert.Same(b, before[1]);
    }

    [Fact]
    public void NodesBeforeSelf_FirstSibling_ReturnsEmpty()
    {
        var parent = HtmlFixture.El("div");
        var a = HtmlFixture.El("span");
        parent.AppendChild(a);

        Assert.Empty(a.NodesBeforeSelf());
    }

    [Fact]
    public void NodesBeforeSelf_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.NodesBeforeSelf().ToList());
    }
}

public sealed class HtmlNodeExtensionsRemoveTests
{
    [Fact]
    public void Remove_DetachesNodeFromParent()
    {
        var (_, parent, child1, _) = HtmlFixture.BuildTree();

        child1.Remove();

        Assert.Null(child1.ParentNode);
        Assert.DoesNotContain(child1, parent.ChildNodes);
    }

    [Fact]
    public void Remove_ParentChildCountDecreases()
    {
        var parent = HtmlFixture.El("div");
        var child = HtmlFixture.El("span");
        parent.AppendChild(child);

        var countBefore = parent.ChildCount;
        child.Remove();

        Assert.Equal(countBefore - 1, parent.ChildCount);
    }

    [Fact]
    public void Remove_OnDetachedNode_IsNoOp()
    {
        var node = HtmlFixture.El("p");

        // Must not throw.
        node.Remove();

        Assert.Null(node.ParentNode);
    }

    [Fact]
    public void Remove_ThrowsArgumentNullException_WhenNodeIsNull()
    {
        HtmlNode? node = null;
        Assert.Throws<ArgumentNullException>(() => node!.Remove());
    }
}

// ===========================================================================
// 2. HtmlElementExtensions
// ===========================================================================

public sealed class HtmlElementExtensionsClassTests
{
    [Fact]
    public void HasClass_ReturnsTrueWhenClassPresent()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo bar baz";

        Assert.True(el.HasClass("bar"));
    }

    [Fact]
    public void HasClass_ReturnsFalseWhenClassAbsent()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo bar";

        Assert.False(el.HasClass("baz"));
    }

    [Fact]
    public void HasClass_ReturnsFalseOnEmptyClassAttribute()
    {
        var el = HtmlFixture.El("div");

        Assert.False(el.HasClass("any"));
    }

    [Fact]
    public void HasClass_IsCaseSensitive()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "Foo";

        Assert.False(el.HasClass("foo"));
    }

    [Fact]
    public void HasClass_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.HasClass("x"));
    }

    [Fact]
    public void HasClass_ThrowsArgumentNullException_WhenClassNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").HasClass(null!));
    }

    [Fact]
    public void AddClass_AppendsClassWhenAbsent()
    {
        var el = HtmlFixture.El("div");

        el.AddClass("active");

        Assert.True(el.HasClass("active"));
    }

    [Fact]
    public void AddClass_SetsFirstClassWithoutLeadingSpace()
    {
        var el = HtmlFixture.El("div");

        el.AddClass("first");

        Assert.Equal("first", el.ClassName);
    }

    [Fact]
    public void AddClass_AppendsToExistingClasses()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo";

        el.AddClass("bar");

        Assert.Equal("foo bar", el.ClassName);
    }

    [Fact]
    public void AddClass_IsIdempotent_WhenClassAlreadyPresent()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo bar";

        el.AddClass("foo");

        Assert.Equal("foo bar", el.ClassName);
    }

    [Fact]
    public void AddClass_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.AddClass("x"));
    }

    [Fact]
    public void AddClass_ThrowsArgumentNullException_WhenClassNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").AddClass(null!));
    }

    [Fact]
    public void RemoveClass_RemovesTargetClass()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo bar baz";

        el.RemoveClass("bar");

        Assert.False(el.HasClass("bar"));
        Assert.True(el.HasClass("foo"));
        Assert.True(el.HasClass("baz"));
    }

    [Fact]
    public void RemoveClass_NoOpWhenClassAbsent()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo";

        el.RemoveClass("nonexistent");

        Assert.Equal("foo", el.ClassName);
    }

    [Fact]
    public void RemoveClass_NoOpOnEmptyClassAttribute()
    {
        var el = HtmlFixture.El("div");

        // Must not throw.
        el.RemoveClass("any");

        Assert.Equal(string.Empty, el.ClassName);
    }

    [Fact]
    public void RemoveClass_RemovingLastClass_YieldsEmptyString()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "only";

        el.RemoveClass("only");

        Assert.Equal(string.Empty, el.ClassName);
    }

    [Fact]
    public void RemoveClass_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.RemoveClass("x"));
    }

    [Fact]
    public void RemoveClass_ThrowsArgumentNullException_WhenClassNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").RemoveClass(null!));
    }

    [Fact]
    public void ToggleClass_AddsClassWhenAbsent()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo";

        el.ToggleClass("bar");

        Assert.True(el.HasClass("bar"));
    }

    [Fact]
    public void ToggleClass_RemovesClassWhenPresent()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foo bar";

        el.ToggleClass("foo");

        Assert.False(el.HasClass("foo"));
        Assert.True(el.HasClass("bar"));
    }

    [Fact]
    public void ToggleClass_TwiceRestoresOriginalState()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "active";

        el.ToggleClass("active");
        el.ToggleClass("active");

        Assert.True(el.HasClass("active"));
    }

    [Fact]
    public void ToggleClass_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.ToggleClass("x"));
    }

    [Fact]
    public void ToggleClass_ThrowsArgumentNullException_WhenClassNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").ToggleClass(null!));
    }
}

public sealed class HtmlElementExtensionsDataTests
{
    [Fact]
    public void Data_Getter_ReturnsAttributeValueForKey()
    {
        var el = HtmlFixture.El("div");
        el.SetAttribute("data-user-id", "42");

        var result = el.Data("user-id");

        Assert.Equal("42", result);
    }

    [Fact]
    public void Data_Getter_ReturnsNull_WhenKeyAbsent()
    {
        var el = HtmlFixture.El("div");

        Assert.Null(el.Data("missing"));
    }

    [Fact]
    public void Data_Setter_PrefixesKeyWithDataDash()
    {
        var el = HtmlFixture.El("div");

        el.Data("value", "99");

        Assert.Equal("99", el.GetAttributeValue("data-value"));
    }

    [Fact]
    public void Data_Setter_OverwritesExistingDataAttribute()
    {
        var el = HtmlFixture.El("div");
        el.SetAttribute("data-count", "1");

        el.Data("count", "2");

        Assert.Equal("2", el.Data("count"));
    }

    [Fact]
    public void Data_Getter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Data("key"));
    }

    [Fact]
    public void Data_Getter_ThrowsArgumentNullException_WhenKeyIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Data(null!));
    }

    [Fact]
    public void Data_Setter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Data("k", "v"));
    }

    [Fact]
    public void Data_Setter_ThrowsArgumentNullException_WhenKeyIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Data(null!, "v"));
    }

    [Fact]
    public void Data_Setter_ThrowsArgumentNullException_WhenValueIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Data("k", null!));
    }
}

public sealed class HtmlElementExtensionsHtmlTextTests
{
    [Fact]
    public void Html_Getter_ReturnsInnerHtml()
    {
        var doc = HtmlParser.Parse("<div><span>hello</span></div>");
        var div = doc.GetElementsByTagName("div").First();

        var html = div.Html();

        Assert.Contains("<span>", html);
        Assert.Contains("hello", html);
    }

    [Fact]
    public void Html_Setter_ReplacesAllChildren()
    {
        var doc = HtmlParser.Parse("<div><p>old</p></div>");
        var div = doc.GetElementsByTagName("div").First();

        div.Html("<span>new</span>");

        // The inner content should now contain a span with the new text.
        Assert.Contains("<span>", div.InnerHtml);
        Assert.Contains("new", div.InnerText);
        Assert.DoesNotContain("old", div.InnerText);
    }

    [Fact]
    public void Html_Setter_EmptyString_ClearsChildren()
    {
        var div = HtmlFixture.El("div");
        div.AppendChild(HtmlFixture.El("span"));

        div.Html(string.Empty);

        Assert.Equal(0, div.ChildCount);
    }

    [Fact]
    public void Html_Getter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Html());
    }

    [Fact]
    public void Html_Setter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Html("<p/>"));
    }

    [Fact]
    public void Html_Setter_ThrowsArgumentNullException_WhenHtmlIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Html(null!));
    }

    [Fact]
    public void Text_Getter_ReturnsInnerText()
    {
        var doc = HtmlParser.Parse("<p>hello world</p>");
        var p = doc.GetElementsByTagName("p").First();

        Assert.Equal("hello world", p.Text());
    }

    [Fact]
    public void Text_Setter_ReplacesChildrenWithSingleTextNode()
    {
        var doc = HtmlParser.Parse("<div><span>old</span></div>");
        var div = doc.GetElementsByTagName("div").First();

        div.Text("new text");

        Assert.Equal("new text", div.InnerText);
        Assert.Equal(1, div.ChildCount);
        Assert.IsType<HtmlTextNode>(div.FirstChild);
    }

    [Fact]
    public void Text_Setter_EmptyString_ClearsChildren()
    {
        var div = HtmlFixture.El("div");
        div.AppendChild(new HtmlTextNode("content"));

        div.Text(string.Empty);

        Assert.Equal(0, div.ChildCount);
    }

    [Fact]
    public void Text_Getter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Text());
    }

    [Fact]
    public void Text_Setter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Text("hi"));
    }

    [Fact]
    public void Text_Setter_ThrowsArgumentNullException_WhenTextIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Text(null!));
    }
}

public sealed class HtmlElementExtensionsAttrTests
{
    [Fact]
    public void Attr_Getter_ReturnsAttributeValue()
    {
        var el = HtmlFixture.El("a");
        el.SetAttribute("href", "https://example.com");

        Assert.Equal("https://example.com", el.Attr("href"));
    }

    [Fact]
    public void Attr_Getter_ReturnsNull_WhenAttributeAbsent()
    {
        Assert.Null(HtmlFixture.El("div").Attr("data-missing"));
    }

    [Fact]
    public void Attr_Getter_IsCaseInsensitive()
    {
        var el = HtmlFixture.El("input");
        el.SetAttribute("TYPE", "text");

        Assert.Equal("text", el.Attr("type"));
    }

    [Fact]
    public void Attr_Setter_SetsAttribute()
    {
        var el = HtmlFixture.El("input");

        el.Attr("type", "checkbox");

        Assert.Equal("checkbox", el.GetAttributeValue("type"));
    }

    [Fact]
    public void Attr_Setter_OverwritesExistingAttribute()
    {
        var el = HtmlFixture.El("input");
        el.SetAttribute("type", "text");

        el.Attr("type", "email");

        Assert.Equal("email", el.GetAttributeValue("type"));
    }

    [Fact]
    public void Attr_Getter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Attr("href"));
    }

    [Fact]
    public void Attr_Getter_ThrowsArgumentNullException_WhenNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Attr(null!));
    }

    [Fact]
    public void Attr_Setter_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Attr("id", "x"));
    }

    [Fact]
    public void Attr_Setter_ThrowsArgumentNullException_WhenNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Attr(null!, "v"));
    }

    [Fact]
    public void Attr_Setter_ThrowsArgumentNullException_WhenValueIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HtmlFixture.El("div").Attr("id", null!));
    }
}

public sealed class HtmlElementExtensionsStructuralTests
{
    [Fact]
    public void Wrap_InsertsWrapperAtOriginalPosition()
    {
        var parent = HtmlFixture.El("div");
        var target = HtmlFixture.El("span");
        var wrapper = HtmlFixture.El("section");
        parent.AppendChild(target);

        target.Wrap(wrapper);

        Assert.Same(wrapper, parent.FirstChild);
        Assert.Same(target, wrapper.FirstChild);
    }

    [Fact]
    public void Wrap_PreservesAdjacentSiblings()
    {
        var parent = HtmlFixture.El("div");
        var before = HtmlFixture.El("p");
        var target = HtmlFixture.El("span");
        var after = HtmlFixture.El("em");
        parent.AppendChild(before);
        parent.AppendChild(target);
        parent.AppendChild(after);
        var wrapper = HtmlFixture.El("article");

        target.Wrap(wrapper);

        var children = parent.ChildNodes.ToList();
        Assert.Equal(3, children.Count);
        Assert.Same(before, children[0]);
        Assert.Same(wrapper, children[1]);
        Assert.Same(after, children[2]);
    }

    [Fact]
    public void Wrap_ThrowsInvalidOperationException_WhenElementIsDetached()
    {
        var detached = HtmlFixture.El("span");
        var wrapper = HtmlFixture.El("div");

        Assert.Throws<InvalidOperationException>(() => detached.Wrap(wrapper));
    }

    [Fact]
    public void Wrap_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Wrap(HtmlFixture.El("div")));
    }

    [Fact]
    public void Wrap_ThrowsArgumentNullException_WhenWrapperIsNull()
    {
        var parent = HtmlFixture.El("div");
        var target = HtmlFixture.El("span");
        parent.AppendChild(target);

        Assert.Throws<ArgumentNullException>(() => target.Wrap(null!));
    }

    [Fact]
    public void Unwrap_ReplacesElementWithItsChildren()
    {
        var parent = HtmlFixture.El("div");
        var wrapper = HtmlFixture.El("section");
        var child1 = HtmlFixture.El("p");
        var child2 = HtmlFixture.El("p");
        wrapper.AppendChild(child1);
        wrapper.AppendChild(child2);
        parent.AppendChild(wrapper);

        wrapper.Unwrap();

        var parentChildren = parent.ChildNodes.ToList();
        Assert.Equal(2, parentChildren.Count);
        Assert.Same(child1, parentChildren[0]);
        Assert.Same(child2, parentChildren[1]);
        Assert.Null(wrapper.ParentNode);
    }

    [Fact]
    public void Unwrap_EmptyElement_RemovesElementAndLeavesNoChildren()
    {
        var parent = HtmlFixture.El("div");
        var wrapper = HtmlFixture.El("section");
        parent.AppendChild(wrapper);

        wrapper.Unwrap();

        Assert.Equal(0, parent.ChildCount);
    }

    [Fact]
    public void Unwrap_ThrowsInvalidOperationException_WhenElementIsDetached()
    {
        var detached = HtmlFixture.El("div");

        Assert.Throws<InvalidOperationException>(() => detached.Unwrap());
    }

    [Fact]
    public void Unwrap_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Unwrap());
    }

    [Fact]
    public void Empty_RemovesAllChildren()
    {
        var parent = HtmlFixture.El("div");
        parent.AppendChild(HtmlFixture.El("span"));
        parent.AppendChild(new HtmlTextNode("text"));
        parent.AppendChild(HtmlFixture.El("em"));

        parent.Empty();

        Assert.Equal(0, parent.ChildCount);
        Assert.Null(parent.FirstChild);
        Assert.Null(parent.LastChild);
    }

    [Fact]
    public void Empty_OnAlreadyEmptyElement_IsNoOp()
    {
        var el = HtmlFixture.El("p");

        // Must not throw.
        el.Empty();

        Assert.Equal(0, el.ChildCount);
    }

    [Fact]
    public void Empty_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.Empty());
    }

    [Fact]
    public void ReplaceWith_SubstitutesElementInParent()
    {
        var parent = HtmlFixture.El("div");
        var target = HtmlFixture.El("p");
        var replacement = HtmlFixture.El("article");
        parent.AppendChild(target);

        target.ReplaceWith(replacement);

        Assert.Same(replacement, parent.FirstChild);
        Assert.Null(target.ParentNode);
    }

    [Fact]
    public void ReplaceWith_PreservesPosition_AmongSiblings()
    {
        var parent = HtmlFixture.El("div");
        var before = HtmlFixture.El("span");
        var target = HtmlFixture.El("p");
        var after = HtmlFixture.El("em");
        parent.AppendChild(before);
        parent.AppendChild(target);
        parent.AppendChild(after);
        var replacement = HtmlFixture.El("strong");

        target.ReplaceWith(replacement);

        var children = parent.ChildNodes.ToList();
        Assert.Equal(3, children.Count);
        Assert.Same(before, children[0]);
        Assert.Same(replacement, children[1]);
        Assert.Same(after, children[2]);
    }

    [Fact]
    public void ReplaceWith_ThrowsInvalidOperationException_WhenElementIsDetached()
    {
        var detached = HtmlFixture.El("p");
        var replacement = HtmlFixture.El("span");

        Assert.Throws<InvalidOperationException>(() => detached.ReplaceWith(replacement));
    }

    [Fact]
    public void ReplaceWith_ThrowsArgumentNullException_WhenElementIsNull()
    {
        HtmlElement? el = null;
        Assert.Throws<ArgumentNullException>(() => el!.ReplaceWith(HtmlFixture.El("div")));
    }

    [Fact]
    public void ReplaceWith_ThrowsArgumentNullException_WhenReplacementIsNull()
    {
        var parent = HtmlFixture.El("div");
        var target = HtmlFixture.El("p");
        parent.AppendChild(target);

        Assert.Throws<ArgumentNullException>(() => target.ReplaceWith(null!));
    }
}

// ===========================================================================
// 3. HtmlCollectionExtensions
// ===========================================================================

public sealed class HtmlCollectionExtensionsElementsTests
{
    [Fact]
    public void Elements_FiltersToElementsOnly()
    {
        var nodes = new List<HtmlNode>
        {
            HtmlFixture.El("div"),
            new HtmlTextNode("text"),
            HtmlFixture.El("span"),
            new HtmlComment("comment"),
        };

        var result = nodes.Elements().ToList();

        Assert.Equal(2, result.Count);
        Assert.All(result, r => Assert.IsType<HtmlElement>(r));
    }

    [Fact]
    public void Elements_EmptySequence_ReturnsEmpty()
    {
        Assert.Empty(Enumerable.Empty<HtmlNode>().Elements());
    }

    [Fact]
    public void Elements_ThrowsArgumentNullException_WhenNodesIsNull()
    {
        IEnumerable<HtmlNode>? nodes = null;
        Assert.Throws<ArgumentNullException>(() => nodes!.Elements().ToList());
    }

    [Fact]
    public void Elements_TagName_FiltersElementsByTag()
    {
        var nodes = new List<HtmlNode>
        {
            HtmlFixture.El("div"),
            HtmlFixture.El("span"),
            new HtmlTextNode("text"),
            HtmlFixture.El("span"),
        };

        var result = nodes.Elements("span").ToList();

        Assert.Equal(2, result.Count);
        Assert.All(result, r => Assert.Equal("span", r.LocalName));
    }

    [Fact]
    public void Elements_TagName_IsCaseInsensitive()
    {
        var nodes = new List<HtmlNode> { HtmlFixture.El("DIV") };

        var result = nodes.Elements("div").ToList();

        Assert.Single(result);
    }

    [Fact]
    public void Elements_TagName_ThrowsArgumentNullException_WhenNodesIsNull()
    {
        IEnumerable<HtmlNode>? nodes = null;
        Assert.Throws<ArgumentNullException>(() => nodes!.Elements("div").ToList());
    }

    [Fact]
    public void Elements_TagName_ThrowsArgumentNullException_WhenTagNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => Enumerable.Empty<HtmlNode>().Elements(null!).ToList());
    }
}

public sealed class HtmlCollectionExtensionsDescendantsTests
{
    [Fact]
    public void Descendants_FlattensDescendantsOfAllNodes()
    {
        var doc = HtmlParser.Parse("<ul><li><span>a</span></li><li><em>b</em></li></ul>");
        var items = doc.GetElementsByTagName("li");

        var descendants = items.Descendants().ToList();

        Assert.Contains(descendants, n => n is HtmlElement e && e.LocalName == "span");
        Assert.Contains(descendants, n => n is HtmlElement e && e.LocalName == "em");
    }

    [Fact]
    public void Descendants_EmptySequence_ReturnsEmpty()
    {
        Assert.Empty(Enumerable.Empty<HtmlNode>().Descendants());
    }

    [Fact]
    public void Descendants_ThrowsArgumentNullException_WhenNodesIsNull()
    {
        IEnumerable<HtmlNode>? nodes = null;
        Assert.Throws<ArgumentNullException>(() => nodes!.Descendants().ToList());
    }

    [Fact]
    public void DescendantElements_ReturnsOnlyElementDescendants()
    {
        var parent = HtmlFixture.El("div");
        var child = HtmlFixture.El("p");
        parent.AppendChild(new HtmlTextNode("txt"));
        parent.AppendChild(child);
        child.AppendChild(new HtmlTextNode("inner"));
        child.AppendChild(HtmlFixture.El("span"));

        var elements = new List<HtmlNode> { parent }.DescendantElements().ToList();

        Assert.All(elements, e => Assert.IsType<HtmlElement>(e));
        Assert.Equal(2, elements.Count); // p and span
    }

    [Fact]
    public void DescendantElements_ThrowsArgumentNullException_WhenNodesIsNull()
    {
        IEnumerable<HtmlNode>? nodes = null;
        Assert.Throws<ArgumentNullException>(() => nodes!.DescendantElements().ToList());
    }
}

public sealed class HtmlCollectionExtensionsAttrTests
{
    [Fact]
    public void Attr_Getter_ReturnsValueFromFirstMatchingElement()
    {
        var a = HtmlFixture.El("div");
        var b = HtmlFixture.El("div");
        a.SetAttribute("id", "first");
        b.SetAttribute("id", "second");

        var result = new[] { a, b }.Attr("id");

        Assert.Equal("first", result);
    }

    [Fact]
    public void Attr_Getter_SkipsElementsWithoutAttribute_ReturnsFirstMatch()
    {
        var noAttr = HtmlFixture.El("div");
        var withAttr = HtmlFixture.El("div");
        withAttr.SetAttribute("data-role", "main");

        var result = new[] { noAttr, withAttr }.Attr("data-role");

        Assert.Equal("main", result);
    }

    [Fact]
    public void Attr_Getter_ReturnsNull_WhenNoElementHasAttribute()
    {
        var elements = new[] { HtmlFixture.El("div"), HtmlFixture.El("span") };

        Assert.Null(elements.Attr("nonexistent"));
    }

    [Fact]
    public void Attr_Getter_EmptySequence_ReturnsNull()
    {
        Assert.Null(Enumerable.Empty<HtmlElement>().Attr("any"));
    }

    [Fact]
    public void Attr_Getter_ThrowsArgumentNullException_WhenElementsIsNull()
    {
        IEnumerable<HtmlElement>? elements = null;
        Assert.Throws<ArgumentNullException>(() => elements!.Attr("id"));
    }

    [Fact]
    public void Attr_Getter_ThrowsArgumentNullException_WhenNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => Enumerable.Empty<HtmlElement>().Attr(null!));
    }

    [Fact]
    public void Attr_Setter_SetsAttributeOnAllElements()
    {
        var a = HtmlFixture.El("div");
        var b = HtmlFixture.El("div");
        var c = HtmlFixture.El("div");

        new[] { a, b, c }.Attr("role", "region");

        Assert.Equal("region", a.GetAttributeValue("role"));
        Assert.Equal("region", b.GetAttributeValue("role"));
        Assert.Equal("region", c.GetAttributeValue("role"));
    }

    [Fact]
    public void Attr_Setter_OverwritesExistingValues()
    {
        var el = HtmlFixture.El("div");
        el.SetAttribute("lang", "en");

        new[] { el }.Attr("lang", "fr");

        Assert.Equal("fr", el.GetAttributeValue("lang"));
    }

    [Fact]
    public void Attr_Setter_ThrowsArgumentNullException_WhenElementsIsNull()
    {
        IEnumerable<HtmlElement>? elements = null;
        Assert.Throws<ArgumentNullException>(() => elements!.Attr("id", "v"));
    }

    [Fact]
    public void Attr_Setter_ThrowsArgumentNullException_WhenNameIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => Enumerable.Empty<HtmlElement>().Attr(null!, "v"));
    }

    [Fact]
    public void Attr_Setter_ThrowsArgumentNullException_WhenValueIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => Enumerable.Empty<HtmlElement>().Attr("id", null!));
    }
}

public sealed class HtmlCollectionExtensionsContentTests
{
    [Fact]
    public void Text_ConcatenatesInnerTextOfAllElements()
    {
        var doc = HtmlParser.Parse("<p>Hello</p><p> World</p>");
        var paragraphs = doc.GetElementsByTagName("p");

        var result = paragraphs.Text();

        Assert.Equal("Hello World", result);
    }

    [Fact]
    public void Text_EmptySequence_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, Enumerable.Empty<HtmlElement>().Text());
    }

    [Fact]
    public void Text_ThrowsArgumentNullException_WhenElementsIsNull()
    {
        IEnumerable<HtmlElement>? elements = null;
        Assert.Throws<ArgumentNullException>(() => elements!.Text());
    }

    [Fact]
    public void Html_ConcatenatesOuterHtmlOfAllElements()
    {
        var a = HtmlFixture.El("span");
        a.AppendChild(new HtmlTextNode("A"));
        var b = HtmlFixture.El("em");
        b.AppendChild(new HtmlTextNode("B"));

        var result = new[] { a, b }.Html();

        Assert.Equal("<span>A</span><em>B</em>", result);
    }

    [Fact]
    public void Html_EmptySequence_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, Enumerable.Empty<HtmlElement>().Html());
    }

    [Fact]
    public void Html_ThrowsArgumentNullException_WhenElementsIsNull()
    {
        IEnumerable<HtmlElement>? elements = null;
        Assert.Throws<ArgumentNullException>(() => elements!.Html());
    }
}

public sealed class HtmlCollectionExtensionsWhereTests
{
    [Fact]
    public void Where_WithIndex_FiltersUsingIndexPredicate()
    {
        var elements = new[]
        {
            HtmlFixture.El("div"),
            HtmlFixture.El("span"),
            HtmlFixture.El("p"),
            HtmlFixture.El("em"),
        };

        // Keep elements at even indices (0, 2).
        var result = elements.Where((_, i) => i % 2 == 0).ToList();

        Assert.Equal(2, result.Count);
        Assert.Same(elements[0], result[0]);
        Assert.Same(elements[2], result[1]);
    }

    [Fact]
    public void Where_WithIndex_IndexIsZeroBased()
    {
        var captured = new List<int>();
        var elements = new[]
        {
            HtmlFixture.El("a"),
            HtmlFixture.El("b"),
            HtmlFixture.El("c"),
        };

        elements.Where((_, i) =>
        {
            captured.Add(i);
            return true;
        }).ToList();

        Assert.Equal([0, 1, 2], captured);
    }

    [Fact]
    public void Where_WithIndex_EmptySequence_ReturnsEmpty()
    {
        Assert.Empty(Enumerable.Empty<HtmlElement>().Where((_, _) => true));
    }

    [Fact]
    public void Where_WithIndex_ThrowsArgumentNullException_WhenElementsIsNull()
    {
        IEnumerable<HtmlElement>? elements = null;
        Assert.Throws<ArgumentNullException>(() => elements!.Where((_, _) => true).ToList());
    }

    [Fact]
    public void Where_WithIndex_ThrowsArgumentNullException_WhenPredicateIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => Enumerable.Empty<HtmlElement>().Where((Func<HtmlElement, int, bool>)null!).ToList());
    }
}

// ===========================================================================
// 4. Edge Cases
// ===========================================================================

public sealed class HtmlExtensionsEdgeCaseTests
{
    // -------------------------------------------------------------------------
    // Detached nodes
    // -------------------------------------------------------------------------

    [Fact]
    public void Ancestors_OnDetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("div").Ancestors());
    }

    [Fact]
    public void Elements_OnDetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("div").Elements());
    }

    [Fact]
    public void Descendants_OnDetachedLeaf_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("br").Descendants());
    }

    [Fact]
    public void FollowingSiblings_OnDetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("p").FollowingSiblings());
    }

    [Fact]
    public void PrecedingSiblings_OnDetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("p").PrecedingSiblings());
    }

    [Fact]
    public void NodesAfterSelf_OnDetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("p").NodesAfterSelf());
    }

    [Fact]
    public void NodesBeforeSelf_OnDetachedNode_ReturnsEmpty()
    {
        Assert.Empty(HtmlFixture.El("p").NodesBeforeSelf());
    }

    [Fact]
    public void Remove_OnDetachedNode_DoesNotThrow()
    {
        var node = HtmlFixture.El("p");
        var ex = Record.Exception(() => node.Remove());
        Assert.Null(ex);
    }

    [Fact]
    public void Data_Getter_OnDetachedElement_ReturnsNull_WhenAttributeAbsent()
    {
        Assert.Null(HtmlFixture.El("div").Data("anything"));
    }

    // -------------------------------------------------------------------------
    // Empty collections
    // -------------------------------------------------------------------------

    [Fact]
    public void CollectionElements_OnEmptyList_ReturnsEmpty()
    {
        Assert.Empty(new List<HtmlNode>().Elements());
    }

    [Fact]
    public void CollectionDescendants_OnEmptyList_ReturnsEmpty()
    {
        Assert.Empty(new List<HtmlNode>().Descendants());
    }

    [Fact]
    public void CollectionDescendantElements_OnEmptyList_ReturnsEmpty()
    {
        Assert.Empty(new List<HtmlNode>().DescendantElements());
    }

    [Fact]
    public void CollectionAttrGetter_OnEmptyList_ReturnsNull()
    {
        Assert.Null(new List<HtmlElement>().Attr("href"));
    }

    [Fact]
    public void CollectionAttrSetter_OnEmptyList_DoesNotThrow()
    {
        var ex = Record.Exception(() => new List<HtmlElement>().Attr("id", "x"));
        Assert.Null(ex);
    }

    [Fact]
    public void CollectionText_OnEmptyList_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, new List<HtmlElement>().Text());
    }

    [Fact]
    public void CollectionHtml_OnEmptyList_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, new List<HtmlElement>().Html());
    }

    // -------------------------------------------------------------------------
    // Single-element collections
    // -------------------------------------------------------------------------

    [Fact]
    public void CollectionAttrGetter_SingleElement_ReturnsItsValue()
    {
        var el = HtmlFixture.El("a");
        el.SetAttribute("href", "/home");

        var result = new[] { el }.Attr("href");

        Assert.Equal("/home", result);
    }

    [Fact]
    public void CollectionAttrSetter_SingleElement_SetsAttributeCorrectly()
    {
        var el = HtmlFixture.El("div");

        new[] { el }.Attr("class", "container");

        Assert.Equal("container", el.GetAttributeValue("class"));
    }

    [Fact]
    public void CollectionText_SingleElement_ReturnsItsText()
    {
        var el = HtmlFixture.El("p");
        el.AppendChild(new HtmlTextNode("Hello"));

        Assert.Equal("Hello", new[] { el }.Text());
    }

    [Fact]
    public void CollectionHtml_SingleElement_ReturnsItsOuterHtml()
    {
        var el = HtmlFixture.El("em");
        el.AppendChild(new HtmlTextNode("bold"));

        Assert.Equal("<em>bold</em>", new[] { el }.Html());
    }

    // -------------------------------------------------------------------------
    // Mixed node-type collections
    // -------------------------------------------------------------------------

    [Fact]
    public void CollectionElements_IgnoresTextAndCommentNodes()
    {
        var nodes = new List<HtmlNode>
        {
            new HtmlTextNode("raw text"),
            HtmlFixture.El("p"),
            new HtmlComment("a comment"),
        };

        var result = nodes.Elements().ToList();

        Assert.Single(result);
        Assert.Equal("p", result[0].LocalName);
    }

    [Fact]
    public void CollectionElements_TagName_IgnoresNonMatchingElements()
    {
        var nodes = new List<HtmlNode>
        {
            HtmlFixture.El("div"),
            HtmlFixture.El("span"),
            new HtmlTextNode("text"),
        };

        var result = nodes.Elements("div").ToList();

        Assert.Single(result);
        Assert.Equal("div", result[0].LocalName);
    }

    // -------------------------------------------------------------------------
    // Class manipulation edge cases
    // -------------------------------------------------------------------------

    [Fact]
    public void AddClass_MultipleDistinctClasses_AllStoredCorrectly()
    {
        var el = HtmlFixture.El("div");

        el.AddClass("a");
        el.AddClass("b");
        el.AddClass("c");

        Assert.True(el.HasClass("a"));
        Assert.True(el.HasClass("b"));
        Assert.True(el.HasClass("c"));
    }

    [Fact]
    public void RemoveClass_CaseSensitive_DoesNotRemoveWrongCase()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "Active";

        el.RemoveClass("active"); // different case

        // The class "Active" should remain because removal is case-sensitive.
        Assert.True(el.HasClass("Active"));
    }

    [Fact]
    public void HasClass_DoesNotMatchPartialToken()
    {
        var el = HtmlFixture.El("div");
        el.ClassName = "foobar";

        Assert.False(el.HasClass("foo"));
        Assert.False(el.HasClass("bar"));
    }

    // -------------------------------------------------------------------------
    // Wrap / Unwrap round-trip
    // -------------------------------------------------------------------------

    [Fact]
    public void WrapThenUnwrap_RestoresOriginalTree()
    {
        var parent = HtmlFixture.El("div");
        var target = HtmlFixture.El("p");
        parent.AppendChild(target);
        var wrapper = HtmlFixture.El("section");

        target.Wrap(wrapper);
        wrapper.Unwrap();

        // After unwrap the original target should be a direct child of parent again.
        Assert.Same(parent, target.ParentNode);
        Assert.Same(target, parent.FirstChild);
    }
}
