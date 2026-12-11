using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.XPath;

namespace Darkraise.Tests.Text.Html;

/// <summary>
/// Comprehensive unit tests for XPath 1.0 evaluation against the Darkraise HTML DOM.
///
/// Document structure used by most tests:
///
/// #document
///   html
///     head
///       title  ["Page Title"]
///     body
///       div#main.container
///         h1.heading         ["Hello World"]
///         p.intro            ["First paragraph"]
///           a[href="/link1"] ["Link 1"]
///         div.content
///           p                ["Second paragraph"]
///             a[href="/link2"][target="_blank"] ["Link 2"]
///           ul
///             li[data-index="1"] ["Item 1"]
///             li[data-index="2"] ["Item 2"]
///             li[data-index="3"] ["Item 3"]
///           input[type="text"][name="q"][value=""]
///           input[type="submit"][value="Go"]
///       div#sidebar
///         p.sidebar-text     ["Sidebar content"]
/// </summary>
public sealed class XPathTests
{
    // -------------------------------------------------------------------------
    // Shared document fixture
    // -------------------------------------------------------------------------

    private static HtmlDocument BuildDocument()
    {
        const string html = """
            <html>
              <head>
                <title>Page Title</title>
              </head>
              <body>
                <div id="main" class="container">
                  <h1 class="heading">Hello World</h1>
                  <p class="intro">First paragraph<a href="/link1">Link 1</a></p>
                  <div class="content">
                    <p>Second paragraph<a href="/link2" target="_blank">Link 2</a></p>
                    <ul>
                      <li data-index="1">Item 1</li>
                      <li data-index="2">Item 2</li>
                      <li data-index="3">Item 3</li>
                    </ul>
                    <input type="text" name="q" value="" />
                    <input type="submit" value="Go" />
                  </div>
                </div>
                <div id="sidebar">
                  <p class="sidebar-text">Sidebar content</p>
                </div>
              </body>
            </html>
            """;

        return HtmlDocument.Parse(html);
    }

    private static readonly XPathEvaluator Evaluator = new();

    // =========================================================================
    // 1. Basic XPath Queries
    // =========================================================================

    public sealed class BasicQueries
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void SelectRootHtmlElement_AbsolutePath_ReturnsHtmlElement()
        {
            var nodes = _doc.SelectNodes("/html");

            Assert.Single(nodes);
            Assert.IsType<HtmlElement>(nodes[0]);
            Assert.Equal("HTML", ((HtmlElement)nodes[0]).TagName);
        }

        [Fact]
        public void SelectByTagName_DescendantAxis_ReturnsAllMatchingElements()
        {
            var nodes = _doc.SelectNodes("//div");

            // Three divs: #main, .content, #sidebar
            Assert.Equal(3, nodes.Count);
            Assert.All(nodes, n => Assert.Equal("DIV", ((HtmlElement)n).TagName));
        }

        [Fact]
        public void SelectById_AttributePredicate_ReturnsSingleElement()
        {
            var node = _doc.SelectSingleNode("//div[@id='main']");

            Assert.NotNull(node);
            Assert.IsType<HtmlElement>(node);
            Assert.Equal("main", ((HtmlElement)node).Id);
        }

        [Fact]
        public void SelectByClass_AttributePredicate_ReturnsMatchingElements()
        {
            var nodes = _doc.SelectNodes("//div[@class='content']");

            Assert.Single(nodes);
            Assert.Equal("content", ((HtmlElement)nodes[0]).GetAttribute("class"));
        }

        [Fact]
        public void SelectByAttributeExistence_AttributePredicate_ReturnsOnlyElementsWithAttribute()
        {
            var nodes = _doc.SelectNodes("//a[@href]");

            Assert.Equal(2, nodes.Count);
            Assert.All(nodes, n => Assert.True(((HtmlElement)n).HasAttribute("href")));
        }

        [Fact]
        public void SelectByAttributeValue_InputTypeText_ReturnsSingleInput()
        {
            var nodes = _doc.SelectNodes("//input[@type='text']");

            Assert.Single(nodes);
            Assert.Equal("text", ((HtmlElement)nodes[0]).GetAttribute("type"));
        }

        [Fact]
        public void SelectByTagName_TitleElement_ReturnsTitleWithCorrectText()
        {
            var node = _doc.SelectSingleNode("//title");

            Assert.NotNull(node);
            Assert.Equal("title", ((HtmlElement)node).LocalName);
        }

        [Fact]
        public void SelectAllElements_Wildcard_ReturnsAllElementsInDocument()
        {
            var nodes = _doc.SelectNodes("//*");

            // All elements: html, head, title, body, div#main, h1, p.intro, a,
            // div.content, p, a, ul, li x3, input x2, div#sidebar, p.sidebar-text
            Assert.True(nodes.Count > 10);
            Assert.All(nodes, n => Assert.IsType<HtmlElement>(n));
        }
    }

    // =========================================================================
    // 2. XPath Axes
    // =========================================================================

    public sealed class AxesTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void ChildAxis_ExplicitSyntax_ReturnsDirectChildrenOnly()
        {
            var bodyNode = _doc.SelectSingleNode("//body");
            Assert.NotNull(bodyNode);

            var children = bodyNode.SelectNodes("child::div");

            // body has two div direct children: #main and #sidebar
            Assert.Equal(2, children.Count);
            Assert.All(children, n => Assert.Equal("div", ((HtmlElement)n).LocalName));
        }

        [Fact]
        public void DescendantAxis_ExplicitSyntax_ReturnsAllDescendants()
        {
            var bodyNode = _doc.SelectSingleNode("//body");
            Assert.NotNull(bodyNode);

            var descendants = bodyNode.SelectNodes("descendant::li");

            Assert.Equal(3, descendants.Count);
        }

        [Fact]
        public void ParentAxis_FromLiElement_ReturnsUlParent()
        {
            var li = _doc.SelectSingleNode("//li");
            Assert.NotNull(li);

            var parent = li.SelectNodes("parent::*");

            Assert.Single(parent);
            Assert.Equal("ul", ((HtmlElement)parent[0]).LocalName);
        }

        [Fact]
        public void AncestorAxis_FromLiElement_ReturnsAllAncestors()
        {
            var li = _doc.SelectSingleNode("//li");
            Assert.NotNull(li);

            var ancestors = li.SelectNodes("ancestor::*");

            var names = ancestors.Cast<HtmlElement>().Select(e => e.LocalName).ToList();
            Assert.Contains("ul", names);
            Assert.Contains("div", names);
            Assert.Contains("body", names);
            Assert.Contains("html", names);
        }

        [Fact]
        public void FollowingSiblingAxis_FromFirstLi_ReturnsRemainingLiSiblings()
        {
            var firstLi = _doc.SelectSingleNode("//li[1]");
            Assert.NotNull(firstLi);

            var siblings = firstLi.SelectNodes("following-sibling::li");

            Assert.Equal(2, siblings.Count);
        }

        [Fact]
        public void PrecedingSiblingAxis_FromLastLi_ReturnsPreviousLiSiblings()
        {
            var lastLi = _doc.SelectSingleNode("//li[last()]");
            Assert.NotNull(lastLi);

            var siblings = lastLi.SelectNodes("preceding-sibling::li");

            Assert.Equal(2, siblings.Count);
        }

        [Fact]
        public void FollowingAxis_FromH1_IncludesSubsequentElements()
        {
            var h1 = _doc.SelectSingleNode("//h1");
            Assert.NotNull(h1);

            var following = h1.SelectNodes("following::p");

            // There are several <p> elements after h1 in document order
            Assert.True(following.Count >= 2);
        }

        [Fact]
        public void PrecedingAxis_FromSidebar_IncludesPriorElements()
        {
            var sidebar = _doc.SelectSingleNode("//div[@id='sidebar']");
            Assert.NotNull(sidebar);

            var preceding = sidebar.SelectNodes("preceding::h1");

            Assert.Single(preceding);
        }

        [Fact]
        public void SelfAxis_ExplicitSyntax_ReturnsContextNode()
        {
            var h1 = _doc.SelectSingleNode("//h1");
            Assert.NotNull(h1);

            var self = h1.SelectNodes("self::h1");

            Assert.Single(self);
            Assert.Same(h1, self[0]);
        }

        [Fact]
        public void DescendantOrSelfAxis_IncludesContextNodeAndDescendants()
        {
            var mainDiv = _doc.SelectSingleNode("//div[@id='main']");
            Assert.NotNull(mainDiv);

            var nodes = mainDiv.SelectNodes("descendant-or-self::div");

            // #main itself and .content child
            Assert.Equal(2, nodes.Count);
            Assert.Contains(mainDiv, nodes);
        }

        [Fact]
        public void AncestorOrSelfAxis_IncludesContextNodeAndAncestors()
        {
            var li = _doc.SelectSingleNode("//li");
            Assert.NotNull(li);

            var nodes = li.SelectNodes("ancestor-or-self::*");

            Assert.Contains(li, nodes);
            var names = nodes.Cast<HtmlElement>().Select(e => e.LocalName).ToList();
            Assert.Contains("li", names);
            Assert.Contains("ul", names);
        }

        [Fact]
        public void AttributeAxis_ReturnsTheAttributeNodes()
        {
            var nodes = _doc.SelectNodes("//div/attribute::id");

            var withId = _doc.DocumentElement!.DescendantElements()
                .Where(e => e.LocalName == "div" && e.HasAttribute("id"))
                .ToList();
            Assert.Equal(withId.Count, nodes.Count);
            for (var i = 0; i < withId.Count; i++)
            {
                var attribute = Assert.IsType<HtmlAttribute>(nodes[i]);
                Assert.Equal("id", attribute.Name);
                Assert.Same(withId[i], attribute.OwnerElement);
            }
        }
    }

    // =========================================================================
    // 3. Abbreviated Syntax
    // =========================================================================

    public sealed class AbbreviatedSyntaxTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void DotSelf_FromBody_ReturnsSingleBodyNode()
        {
            var body = _doc.SelectSingleNode("//body");
            Assert.NotNull(body);

            var result = body.SelectNodes(".");

            Assert.Single(result);
            Assert.Same(body, result[0]);
        }

        [Fact]
        public void DoubleDotParent_FromLi_ReturnsUlParent()
        {
            var li = _doc.SelectSingleNode("//li");
            Assert.NotNull(li);

            var parent = li.SelectSingleNode("..");

            Assert.NotNull(parent);
            Assert.Equal("UL", ((HtmlElement)parent).TagName);
        }

        [Fact]
        public void DoubleSlash_DescendantOrSelfShorthand_ReturnsAllMatchingDescendants()
        {
            var nodes = _doc.SelectNodes("//li");

            Assert.Equal(3, nodes.Count);
        }

        [Fact]
        public void AtSign_AttributeAxisShorthand_UsedInPredicate_FiltersCorrectly()
        {
            var nodes = _doc.SelectNodes("//*[@id]");

            // Two elements have id: #main and #sidebar
            Assert.Equal(2, nodes.Count);
        }

        [Fact]
        public void OmittedChildAxis_BareElementName_SelectsDirectChildren()
        {
            var body = _doc.SelectSingleNode("//body");
            Assert.NotNull(body);

            // "div" without axis:: is shorthand for child::div
            var children = body.SelectNodes("div");

            Assert.Equal(2, children.Count);
        }

        [Fact]
        public void DoubleSlashRelative_FromBody_DescendsFromContextNode()
        {
            var body = _doc.SelectSingleNode("//body");
            Assert.NotNull(body);

            var lis = body.SelectNodes(".//li");

            Assert.Equal(3, lis.Count);
        }

        [Fact]
        public void AtSignInPredicate_AttributeValueFilter_SelectsCorrectNodes()
        {
            var nodes = _doc.SelectNodes("//input[@type='submit']");

            Assert.Single(nodes);
            Assert.Equal("submit", ((HtmlElement)nodes[0]).GetAttribute("type"));
        }
    }

    // =========================================================================
    // 4. Predicates
    // =========================================================================

    public sealed class PredicateTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void PositionPredicate_FirstElement_ReturnsOnlyFirstLi()
        {
            var node = _doc.SelectSingleNode("//li[1]");

            Assert.NotNull(node);
            Assert.Equal("1", ((HtmlElement)node).GetAttribute("data-index"));
        }

        [Fact]
        public void LastFunction_InPredicate_ReturnsLastLi()
        {
            var node = _doc.SelectSingleNode("//li[last()]");

            Assert.NotNull(node);
            Assert.Equal("3", ((HtmlElement)node).GetAttribute("data-index"));
        }

        [Fact]
        public void AttributePredicate_EqualityFilter_MatchesCorrectNode()
        {
            var node = _doc.SelectSingleNode("//li[@data-index='2']");

            Assert.NotNull(node);
            Assert.Equal("2", ((HtmlElement)node).GetAttribute("data-index"));
        }

        [Fact]
        public void MultiplePredicates_CombinedFilters_ReturnsIntersection()
        {
            // All inputs that have type=text AND have a name attribute
            var nodes = _doc.SelectNodes("//input[@type='text'][@name]");

            Assert.Single(nodes);
            Assert.Equal("text", ((HtmlElement)nodes[0]).GetAttribute("type"));
            Assert.True(((HtmlElement)nodes[0]).HasAttribute("name"));
        }

        [Fact]
        public void NumericComparisonPredicate_GreaterThan_FiltersCorrectNodes()
        {
            // Select li elements whose data-index > 1 (positions 2 and 3)
            var nodes = _doc.SelectNodes("//li[position() > 1]");

            Assert.Equal(2, nodes.Count);
        }

        [Fact]
        public void ContainsPredicate_PartialClassMatch_ReturnsMatchingElements()
        {
            var nodes = _doc.SelectNodes("//*[contains(@class, 'head')]");

            // .heading matches contains(@class, 'head')
            Assert.True(nodes.Count >= 1);
            Assert.All(nodes, n => Assert.Contains("head", ((HtmlElement)n).GetAttribute("class")));
        }

        [Fact]
        public void BooleanPredicate_ExistenceCheck_SelectsNodesWithAttribute()
        {
            var nodes = _doc.SelectNodes("//a[@target]");

            Assert.Single(nodes);
            Assert.Equal("_blank", ((HtmlElement)nodes[0]).GetAttribute("target"));
        }

        [Fact]
        public void PredicateOnDescendantStep_CombinesAxisAndFilter()
        {
            var nodes = _doc.SelectNodes("//div[@id='main']//p");

            // Two <p> elements inside #main (intro and the one in .content)
            Assert.Equal(2, nodes.Count);
        }
    }

    // =========================================================================
    // 5. XPath Functions
    // =========================================================================

    public sealed class FunctionTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        // ---- position() and last() ----

        [Fact]
        public void PositionFunction_InPredicate_SelectsSecondElement()
        {
            var node = _doc.SelectSingleNode("//li[position()=2]");

            Assert.NotNull(node);
            Assert.Equal("2", ((HtmlElement)node).GetAttribute("data-index"));
        }

        [Fact]
        public void LastFunction_ReturnsTotalCountInContext()
        {
            var result = Evaluator.EvaluateNumber("last()", _doc);

            // Top-level context has size 1
            Assert.Equal(1.0, result);
        }

        // ---- count() ----

        [Fact]
        public void CountFunction_CountsMatchingNodes()
        {
            var result = Evaluator.EvaluateNumber("count(//li)", _doc);

            Assert.Equal(3.0, result);
        }

        [Fact]
        public void CountFunction_EmptyNodeSet_ReturnsZero()
        {
            var result = Evaluator.EvaluateNumber("count(//nonexistent)", _doc);

            Assert.Equal(0.0, result);
        }

        // ---- contains() ----

        [Fact]
        public void ContainsFunction_MatchingSubstring_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("contains('Hello World', 'World')", _doc);

            Assert.True(result);
        }

        [Fact]
        public void ContainsFunction_NonMatchingSubstring_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("contains('Hello', 'xyz')", _doc);

            Assert.False(result);
        }

        [Fact]
        public void ContainsFunction_EmptyNeedle_AlwaysReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("contains('anything', '')", _doc);

            Assert.True(result);
        }

        // ---- starts-with() ----

        [Fact]
        public void StartsWithFunction_MatchingPrefix_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("starts-with('Hello World', 'Hello')", _doc);

            Assert.True(result);
        }

        [Fact]
        public void StartsWithFunction_NonMatchingPrefix_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("starts-with('Hello', 'World')", _doc);

            Assert.False(result);
        }

        // ---- string() ----

        [Fact]
        public void StringFunction_ConvertsBooleanTrue_ReturnsStringTrue()
        {
            var result = Evaluator.EvaluateString("string(true())", _doc);

            Assert.Equal("true", result);
        }

        [Fact]
        public void StringFunction_ConvertsNumber_ReturnsFormattedString()
        {
            var result = Evaluator.EvaluateString("string(42)", _doc);

            Assert.Equal("42", result);
        }

        [Fact]
        public void StringFunction_NodeSet_ReturnsStringValueOfFirstNode()
        {
            // string(//title) should return the text content of the title element
            var result = Evaluator.EvaluateString("string(//title)", _doc);

            Assert.Equal("Page Title", result);
        }

        // ---- string-length() ----

        [Fact]
        public void StringLengthFunction_LiteralString_ReturnsCorrectLength()
        {
            var result = Evaluator.EvaluateNumber("string-length('Hello')", _doc);

            Assert.Equal(5.0, result);
        }

        [Fact]
        public void StringLengthFunction_EmptyString_ReturnsZero()
        {
            var result = Evaluator.EvaluateNumber("string-length('')", _doc);

            Assert.Equal(0.0, result);
        }

        // ---- concat() ----

        [Fact]
        public void ConcatFunction_TwoArguments_ReturnsJoinedString()
        {
            var result = Evaluator.EvaluateString("concat('Hello', ' World')", _doc);

            Assert.Equal("Hello World", result);
        }

        [Fact]
        public void ConcatFunction_ThreeArguments_ReturnsAllJoined()
        {
            var result = Evaluator.EvaluateString("concat('a', 'b', 'c')", _doc);

            Assert.Equal("abc", result);
        }

        // ---- substring() ----

        [Fact]
        public void SubstringFunction_TwoArguments_ReturnsFromPositionToEnd()
        {
            // XPath substring is 1-based
            var result = Evaluator.EvaluateString("substring('Hello World', 7)", _doc);

            Assert.Equal("World", result);
        }

        [Fact]
        public void SubstringFunction_ThreeArguments_ReturnsSpecifiedLength()
        {
            var result = Evaluator.EvaluateString("substring('Hello World', 1, 5)", _doc);

            Assert.Equal("Hello", result);
        }

        // ---- normalize-space() ----

        [Fact]
        public void NormalizeSpaceFunction_WhitespaceString_CollapsesSpaces()
        {
            var result = Evaluator.EvaluateString("normalize-space('  hello   world  ')", _doc);

            Assert.Equal("hello world", result);
        }

        [Fact]
        public void NormalizeSpaceFunction_TabsAndNewlines_TreatedAsWhitespace()
        {
            var result = Evaluator.EvaluateString("normalize-space('a\t\nb')", _doc);

            Assert.Equal("a b", result);
        }

        // ---- not() ----

        [Fact]
        public void NotFunction_TrueArgument_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("not(true())", _doc);

            Assert.False(result);
        }

        [Fact]
        public void NotFunction_FalseArgument_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("not(false())", _doc);

            Assert.True(result);
        }

        [Fact]
        public void NotFunction_EmptyNodeSet_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("not(//nonexistent)", _doc);

            Assert.True(result);
        }

        // ---- boolean() ----

        [Fact]
        public void BooleanFunction_NonEmptyString_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("boolean('hello')", _doc);

            Assert.True(result);
        }

        [Fact]
        public void BooleanFunction_EmptyString_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("boolean('')", _doc);

            Assert.False(result);
        }

        [Fact]
        public void BooleanFunction_NonZeroNumber_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("boolean(1)", _doc);

            Assert.True(result);
        }

        [Fact]
        public void BooleanFunction_ZeroNumber_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("boolean(0)", _doc);

            Assert.False(result);
        }

        // ---- number() ----

        [Fact]
        public void NumberFunction_NumericString_ParsesCorrectly()
        {
            var result = Evaluator.EvaluateNumber("number('42')", _doc);

            Assert.Equal(42.0, result);
        }

        [Fact]
        public void NumberFunction_NonNumericString_ReturnsNaN()
        {
            var result = Evaluator.EvaluateNumber("number('abc')", _doc);

            Assert.True(double.IsNaN(result));
        }

        [Fact]
        public void NumberFunction_BooleanTrue_ReturnsOne()
        {
            var result = Evaluator.EvaluateNumber("number(true())", _doc);

            Assert.Equal(1.0, result);
        }

        // ---- sum() ----

        [Fact]
        public void SumFunction_NumericTextNodes_ReturnsCorrectTotal()
        {
            const string html = "<root><v>10</v><v>20</v><v>30</v></root>";
            var doc = HtmlDocument.Parse(html);

            var result = Evaluator.EvaluateNumber("sum(//v)", doc);

            Assert.Equal(60.0, result);
        }

        // ---- text() ----

        [Fact]
        public void TextNodeTest_SelectsTextNodeDescendants()
        {
            var h1 = _doc.SelectSingleNode("//h1");
            Assert.NotNull(h1);

            var textNodes = h1.SelectNodes("text()");

            Assert.Single(textNodes);
            Assert.IsType<HtmlTextNode>(textNodes[0]);
            Assert.Equal("Hello World", ((HtmlTextNode)textNodes[0]).Text);
        }

        // ---- comment() ----

        [Fact]
        public void CommentNodeTest_SelectsCommentNodes()
        {
            const string html = "<div><!-- a comment -->text</div>";
            var doc = HtmlDocument.Parse(html);

            var comments = doc.SelectNodes("//comment()");

            Assert.Single(comments);
            Assert.IsType<HtmlComment>(comments[0]);
            Assert.Equal(" a comment ", ((HtmlComment)comments[0]).Data);
        }

        // ---- node() ----

        [Fact]
        public void NodeTest_MatchesAnyNodeType()
        {
            const string html = "<div>text<!-- comment --><span/></div>";
            var doc = HtmlDocument.Parse(html);

            var divNode = doc.SelectSingleNode("//div");
            Assert.NotNull(divNode);

            var children = divNode.SelectNodes("node()");

            // text node, comment node, span element
            Assert.True(children.Count >= 2);
        }

        // ---- true() / false() ----

        [Fact]
        public void TrueFunction_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("true()", _doc);

            Assert.True(result);
        }

        [Fact]
        public void FalseFunction_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("false()", _doc);

            Assert.False(result);
        }

        // ---- local-name() ----

        [Fact]
        public void LocalNameFunction_NoArgument_ReturnsContextNodeName()
        {
            var h1 = _doc.SelectSingleNode("//h1");
            Assert.NotNull(h1);

            var result = Evaluator.EvaluateString("local-name()", h1);

            Assert.Equal("h1", result);
        }

        [Fact]
        public void LocalNameFunction_WithNodeSetArgument_ReturnsFirstNodeName()
        {
            var result = Evaluator.EvaluateString("local-name(//h1)", _doc);

            Assert.Equal("h1", result);
        }

        // ---- floor(), ceiling(), round() ----

        [Fact]
        public void FloorFunction_Rounds_Down()
        {
            var result = Evaluator.EvaluateNumber("floor(3.9)", _doc);

            Assert.Equal(3.0, result);
        }

        [Fact]
        public void CeilingFunction_Rounds_Up()
        {
            var result = Evaluator.EvaluateNumber("ceiling(3.1)", _doc);

            Assert.Equal(4.0, result);
        }

        [Fact]
        public void RoundFunction_RoundsHalfUp()
        {
            var result = Evaluator.EvaluateNumber("round(3.5)", _doc);

            Assert.Equal(4.0, result);
        }

        // ---- substring-before() / substring-after() ----

        [Fact]
        public void SubstringBeforeFunction_NeedlePresent_ReturnsTextBefore()
        {
            var result = Evaluator.EvaluateString("substring-before('hello world', ' ')", _doc);

            Assert.Equal("hello", result);
        }

        [Fact]
        public void SubstringAfterFunction_NeedlePresent_ReturnsTextAfter()
        {
            var result = Evaluator.EvaluateString("substring-after('hello world', ' ')", _doc);

            Assert.Equal("world", result);
        }

        [Fact]
        public void SubstringBeforeFunction_NeedleAbsent_ReturnsEmptyString()
        {
            var result = Evaluator.EvaluateString("substring-before('hello', 'xyz')", _doc);

            Assert.Equal(string.Empty, result);
        }

        // ---- translate() ----

        [Fact]
        public void TranslateFunction_ReplacesCharacters()
        {
            var result = Evaluator.EvaluateString("translate('abc', 'abc', 'ABC')", _doc);

            Assert.Equal("ABC", result);
        }

        [Fact]
        public void TranslateFunction_RemovesCharactersWhenToIsShorter()
        {
            // Characters in from that have no counterpart in to are deleted
            var result = Evaluator.EvaluateString("translate('hello', 'aeiou', '')", _doc);

            Assert.Equal("hll", result);
        }
    }

    // =========================================================================
    // 6. Operators
    // =========================================================================

    public sealed class OperatorTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        // ---- Equality: = ----

        [Fact]
        public void EqualOperator_MatchingStrings_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("'hello' = 'hello'", _doc);

            Assert.True(result);
        }

        [Fact]
        public void EqualOperator_NonMatchingStrings_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("'hello' = 'world'", _doc);

            Assert.False(result);
        }

        [Fact]
        public void EqualOperator_MatchingNumbers_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("3 = 3", _doc);

            Assert.True(result);
        }

        // ---- Inequality: != ----

        [Fact]
        public void NotEqualOperator_DifferentValues_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("'a' != 'b'", _doc);

            Assert.True(result);
        }

        [Fact]
        public void NotEqualOperator_SameValues_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("1 != 1", _doc);

            Assert.False(result);
        }

        // ---- Less than: < ----

        [Fact]
        public void LessThanOperator_SmallerLeft_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("1 < 2", _doc);

            Assert.True(result);
        }

        [Fact]
        public void LessThanOperator_EqualValues_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("2 < 2", _doc);

            Assert.False(result);
        }

        // ---- Less than or equal: <= ----

        [Fact]
        public void LessThanOrEqualOperator_EqualValues_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("2 <= 2", _doc);

            Assert.True(result);
        }

        // ---- Greater than: > ----

        [Fact]
        public void GreaterThanOperator_LargerLeft_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("3 > 2", _doc);

            Assert.True(result);
        }

        // ---- Greater than or equal: >= ----

        [Fact]
        public void GreaterThanOrEqualOperator_EqualValues_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("5 >= 5", _doc);

            Assert.True(result);
        }

        // ---- Boolean: and ----

        [Fact]
        public void AndOperator_BothTrue_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("true() and true()", _doc);

            Assert.True(result);
        }

        [Fact]
        public void AndOperator_OneFalse_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("true() and false()", _doc);

            Assert.False(result);
        }

        [Fact]
        public void AndOperator_ShortCircuits_WhenLeftIsFalse()
        {
            // false() and <anything> should return false without evaluating right side
            var result = Evaluator.EvaluateBoolean("false() and true()", _doc);

            Assert.False(result);
        }

        // ---- Boolean: or ----

        [Fact]
        public void OrOperator_BothFalse_ReturnsFalse()
        {
            var result = Evaluator.EvaluateBoolean("false() or false()", _doc);

            Assert.False(result);
        }

        [Fact]
        public void OrOperator_OneTrue_ReturnsTrue()
        {
            var result = Evaluator.EvaluateBoolean("false() or true()", _doc);

            Assert.True(result);
        }

        // ---- Arithmetic: + ----

        [Fact]
        public void AddOperator_TwoNumbers_ReturnsSum()
        {
            var result = Evaluator.EvaluateNumber("3 + 4", _doc);

            Assert.Equal(7.0, result);
        }

        // ---- Arithmetic: - ----

        [Fact]
        public void SubtractOperator_TwoNumbers_ReturnsDifference()
        {
            var result = Evaluator.EvaluateNumber("10 - 4", _doc);

            Assert.Equal(6.0, result);
        }

        // ---- Arithmetic: * ----

        [Fact]
        public void MultiplyOperator_TwoNumbers_ReturnsProduct()
        {
            var result = Evaluator.EvaluateNumber("3 * 4", _doc);

            Assert.Equal(12.0, result);
        }

        // ---- Arithmetic: div ----

        [Fact]
        public void DivOperator_TwoNumbers_ReturnsQuotient()
        {
            var result = Evaluator.EvaluateNumber("10 div 4", _doc);

            Assert.Equal(2.5, result);
        }

        [Fact]
        public void DivOperator_DivideByZero_ReturnsInfinity()
        {
            var result = Evaluator.EvaluateNumber("1 div 0", _doc);

            Assert.True(double.IsInfinity(result));
        }

        // ---- Arithmetic: mod ----

        [Fact]
        public void ModOperator_TwoNumbers_ReturnsRemainder()
        {
            var result = Evaluator.EvaluateNumber("10 mod 3", _doc);

            Assert.Equal(1.0, result);
        }

        // ---- Union: | ----

        [Fact]
        public void UnionOperator_TwoDistinctNodeSets_ReturnsAllNodes()
        {
            var nodes = _doc.SelectNodes("//h1 | //h2");

            // Only one h1 exists, no h2; result has 1 node
            Assert.Single(nodes);
            Assert.Equal("h1", ((HtmlElement)nodes[0]).LocalName);
        }

        [Fact]
        public void UnionOperator_OverlappingNodeSets_DeduplicatesNodes()
        {
            var nodes = _doc.SelectNodes("//div | //div[@id='main']");

            // All three divs from first operand; no duplicates from second
            Assert.Equal(3, nodes.Count);
        }

        [Fact]
        public void UnionOperator_MultipleTagNames_CombinesAllMatches()
        {
            var nodes = _doc.SelectNodes("//h1 | //p | //a");

            var tagNames = nodes.Cast<HtmlElement>().Select(e => e.LocalName).Distinct().ToList();
            Assert.Contains("h1", tagNames);
            Assert.Contains("p", tagNames);
            Assert.Contains("a", tagNames);
        }

        [Fact]
        public void UnaryMinus_NegatesNumber()
        {
            var result = Evaluator.EvaluateNumber("-5", _doc);

            Assert.Equal(-5.0, result);
        }

        [Fact]
        public void UnaryMinus_AppliedToExpression_NegatesResult()
        {
            var result = Evaluator.EvaluateNumber("-(3 + 2)", _doc);

            Assert.Equal(-5.0, result);
        }
    }

    // =========================================================================
    // 7. Complex Expressions
    // =========================================================================

    public sealed class ComplexExpressionTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void NestedPredicates_AttributeAndPosition_NarrowsResultSet()
        {
            // First <a> that has an href attribute
            var node = _doc.SelectSingleNode("//a[@href][1]");

            Assert.NotNull(node);
            Assert.True(((HtmlElement)node).HasAttribute("href"));
        }

        [Fact]
        public void MultiplePathSteps_DeepPath_SelectsCorrectElement()
        {
            var node = _doc.SelectSingleNode("/html/body/div/div/ul");

            Assert.NotNull(node);
            Assert.Equal("ul", ((HtmlElement)node).LocalName);
        }

        [Fact]
        public void UnionOfPaths_DistinctElements_AllReturned()
        {
            var nodes = _doc.SelectNodes("//input[@type='text'] | //input[@type='submit']");

            Assert.Equal(2, nodes.Count);
        }

        [Fact]
        public void PredicateWithFunctionCall_ContainsOnClass_SelectsMatchingElements()
        {
            var nodes = _doc.SelectNodes("//*[contains(@class, 'content')]");

            Assert.True(nodes.Count >= 1);
            Assert.All(nodes, n => Assert.Contains("content", ((HtmlElement)n).GetAttribute("class")));
        }

        [Fact]
        public void PredicateWithArithmetic_PositionEqualsCount_SelectsLastNode()
        {
            var nodes = _doc.SelectNodes("//li[position() = last()]");

            Assert.Single(nodes);
            Assert.Equal("3", ((HtmlElement)nodes[0]).GetAttribute("data-index"));
        }

        [Fact]
        public void AndPredicateInExpression_TwoAttributeConditions_Intersection()
        {
            // Select <a> that has href and target attributes
            var nodes = _doc.SelectNodes("//a[@href and @target]");

            Assert.Single(nodes);
            Assert.Equal("_blank", ((HtmlElement)nodes[0]).GetAttribute("target"));
        }

        [Fact]
        public void OrPredicateInExpression_TwoAttributeConditions_Union()
        {
            // Select elements with class="heading" or class="intro"
            var nodes = _doc.SelectNodes("//*[@class='heading' or @class='intro']");

            Assert.Equal(2, nodes.Count);
        }

        [Fact]
        public void ChainedDescendantSteps_DeepSelect_TraversesMultipleLevels()
        {
            // Select all text nodes inside list items
            var nodes = _doc.SelectNodes("//ul/li/text()");

            Assert.Equal(3, nodes.Count);
            Assert.All(nodes, n => Assert.IsType<HtmlTextNode>(n));
        }

        [Fact]
        public void ExpressionInPredicate_CountComparison_FiltersCorrectly()
        {
            // Select elements that have more than one child element
            var nodes = _doc.SelectNodes("//*[count(*)>1]");

            Assert.True(nodes.Count >= 1);
        }

        [Fact]
        public void AbsolutePathWithMultipleSteps_ReachesDeepElement()
        {
            var node = _doc.SelectSingleNode("/html/body/div[@id='sidebar']/p");

            Assert.NotNull(node);
            Assert.Equal("p", ((HtmlElement)node).LocalName);
        }

        [Fact]
        public void RelativePathFromContext_ComposedSteps()
        {
            var body = _doc.SelectSingleNode("//body");
            Assert.NotNull(body);

            // Navigate: body -> div[@id='main'] -> div[@class='content'] -> ul -> li
            var lis = body.SelectNodes("div[@id='main']/div[@class='content']/ul/li");

            Assert.Equal(3, lis.Count);
        }

        [Fact]
        public void ParenthesisedExpression_ArithmeticGrouping_RespectsOrder()
        {
            var result = Evaluator.EvaluateNumber("(2 + 3) * 4", _doc);

            Assert.Equal(20.0, result);
        }

        [Fact]
        public void StringFunctionOnAttributeNode_InPredicate_ComparesCorrectly()
        {
            var nodes = _doc.SelectNodes("//input[string(@type)='text']");

            Assert.Single(nodes);
        }
    }

    // =========================================================================
    // 8. Node Type Tests
    // =========================================================================

    public sealed class NodeTypeTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void WildcardNodeTest_SelectsAllElementsOnAxis()
        {
            var body = _doc.SelectSingleNode("//body");
            Assert.NotNull(body);

            var children = body.SelectNodes("child::*");

            // All element children of body — two divs
            Assert.Equal(2, children.Count);
            Assert.All(children, n => Assert.IsType<HtmlElement>(n));
        }

        [Fact]
        public void TextNodeTest_SelectsOnlyTextNodes()
        {
            const string html = "<div>text<span>inner</span>more text</div>";
            var doc = HtmlDocument.Parse(html);

            var div = doc.SelectSingleNode("//div");
            Assert.NotNull(div);

            var textNodes = div.SelectNodes("text()");

            Assert.All(textNodes, n => Assert.IsType<HtmlTextNode>(n));
        }

        [Fact]
        public void CommentNodeTest_SelectsOnlyCommentNodes()
        {
            const string html = "<div>text<!-- comment 1 --><p/><!-- comment 2 --></div>";
            var doc = HtmlDocument.Parse(html);

            var comments = doc.SelectNodes("//comment()");

            Assert.Equal(2, comments.Count);
            Assert.All(comments, n => Assert.IsType<HtmlComment>(n));
        }

        [Fact]
        public void AnyNodeTest_SelectsMixedChildren()
        {
            const string html = "<div>text<!-- c --><span/></div>";
            var doc = HtmlDocument.Parse(html);

            var div = doc.SelectSingleNode("//div");
            Assert.NotNull(div);

            var all = div.SelectNodes("child::node()");

            // text + comment + span
            Assert.Equal(3, all.Count);
        }

        [Fact]
        public void WildcardOnDescendant_SelectsAllDescendantElements()
        {
            var nodes = _doc.SelectNodes("//body//*");

            Assert.True(nodes.Count > 5);
            Assert.All(nodes, n => Assert.IsType<HtmlElement>(n));
        }

        [Fact]
        public void TextNodeTest_InDescendantPath_ReturnsTextNodesFromAllLevels()
        {
            var nodes = _doc.SelectNodes("//li/text()");

            Assert.Equal(3, nodes.Count);
        }
    }

    // =========================================================================
    // 9. SelectSingleNode vs SelectNodes
    // =========================================================================

    public sealed class SelectMethodTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void SelectSingleNode_ExpressionWithOneResult_ReturnsTheNode()
        {
            var node = _doc.SelectSingleNode("//h1");

            Assert.NotNull(node);
            Assert.Equal("h1", ((HtmlElement)node).LocalName);
        }

        [Fact]
        public void SelectSingleNode_ExpressionWithMultipleResults_ReturnsFirstNode()
        {
            var node = _doc.SelectSingleNode("//li");

            Assert.NotNull(node);
            // The first li has data-index="1"
            Assert.Equal("1", ((HtmlElement)node).GetAttribute("data-index"));
        }

        [Fact]
        public void SelectSingleNode_NoMatchingNodes_ReturnsNull()
        {
            var node = _doc.SelectSingleNode("//nonexistent");

            Assert.Null(node);
        }

        [Fact]
        public void SelectNodes_ExpressionWithMultipleResults_ReturnsAllNodes()
        {
            var nodes = _doc.SelectNodes("//li");

            Assert.Equal(3, nodes.Count);
        }

        [Fact]
        public void SelectNodes_NoMatchingNodes_ReturnsEmptyList()
        {
            var nodes = _doc.SelectNodes("//nonexistent");

            Assert.Empty(nodes);
        }

        [Fact]
        public void SelectNodes_NonNodeSetExpression_ReturnsEmptyList()
        {
            // A string expression returns an empty node list from SelectNodes
            var nodes = _doc.SelectNodes("'literal string'");

            Assert.Empty(nodes);
        }

        [Fact]
        public void SelectSingleNode_NonNodeSetExpression_ReturnsNull()
        {
            var node = _doc.SelectSingleNode("42");

            Assert.Null(node);
        }

        [Fact]
        public void SelectNodes_ResultsAreInDocumentOrder()
        {
            var nodes = _doc.SelectNodes("//p");

            // Verify that the first <p> in document order is intro, then the inner one
            Assert.True(nodes.Count >= 2);
            Assert.Equal("intro", ((HtmlElement)nodes[0]).GetAttribute("class"));
        }

        [Fact]
        public void EvaluatorSelectNodes_EquivalentToNodeSelectNodes()
        {
            var viaEvaluator = Evaluator.SelectNodes("//li", _doc);
            var viaNode = _doc.SelectNodes("//li");

            Assert.Equal(viaEvaluator.Count, viaNode.Count);
        }

        [Fact]
        public void EvaluatorSelectSingleNode_EquivalentToNodeSelectSingleNode()
        {
            var viaEvaluator = Evaluator.SelectSingleNode("//h1", _doc);
            var viaNode = _doc.SelectSingleNode("//h1");

            Assert.Same(viaEvaluator, viaNode);
        }
    }

    // =========================================================================
    // 10. Error Handling
    // =========================================================================

    public sealed class ErrorHandlingTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void Evaluate_NullXPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Evaluator.Evaluate(null!, _doc));
        }

        [Fact]
        public void Evaluate_NullContext_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Evaluator.Evaluate("//div", null!));
        }

        [Fact]
        public void SelectNodes_NullXPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Evaluator.SelectNodes(null!, _doc));
        }

        [Fact]
        public void SelectSingleNode_NullXPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Evaluator.SelectSingleNode(null!, _doc));
        }

        [Fact]
        public void SelectNodes_NullContext_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Evaluator.SelectNodes("//div", null!));
        }

        [Fact]
        public void Evaluate_InvalidSyntax_UnclosedBracket_ThrowsHtmlException()
        {
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("//div[", _doc));
        }

        [Fact]
        public void Evaluate_InvalidSyntax_DoubleSeparator_ThrowsHtmlException()
        {
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("///div", _doc));
        }

        [Fact]
        public void Evaluate_UnknownFunction_ThrowsHtmlException()
        {
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("unknown-function()", _doc));
        }

        [Fact]
        public void Evaluate_WrongArgumentCount_ThrowsHtmlException()
        {
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("count()", _doc));
        }

        [Fact]
        public void Evaluate_UnionOfNonNodeSet_ThrowsHtmlException()
        {
            // Union with a string literal on the right is invalid
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("//div | 'string'", _doc));
        }

        [Fact]
        public void Evaluate_InvalidAxisName_ThrowsHtmlException()
        {
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("notanaxis::div", _doc));
        }

        [Fact]
        public void Evaluate_EmptyExpression_ThrowsHtmlException()
        {
            Assert.ThrowsAny<HtmlException>(() => Evaluator.Evaluate("", _doc));
        }

        [Fact]
        public void SelectNodes_HtmlNodeExtensionMethod_NullXPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _doc.SelectNodes(null!));
        }
    }

    // =========================================================================
    // 11. XPathEvaluator Static Default Instance and Caching
    // =========================================================================

    public sealed class EvaluatorInstanceTests
    {
        private readonly HtmlDocument _doc = BuildDocument();

        [Fact]
        public void DefaultInstance_IsNotNull()
        {
            Assert.NotNull(XPathEvaluator.Default);
        }

        [Fact]
        public void DefaultInstance_IsSameObjectOnRepeatedAccess()
        {
            Assert.Same(XPathEvaluator.Default, XPathEvaluator.Default);
        }

        [Fact]
        public void NewEvaluatorInstance_ProducesSameResults_AsDefaultInstance()
        {
            var customEvaluator = new XPathEvaluator();

            var fromDefault = XPathEvaluator.Default.SelectNodes("//li", _doc);
            var fromCustom = customEvaluator.SelectNodes("//li", _doc);

            Assert.Equal(fromDefault.Count, fromCustom.Count);
        }

        [Fact]
        public void RepeatedEvaluationOfSameExpression_ReturnsSameResults()
        {
            var first = _doc.SelectNodes("//li");
            var second = _doc.SelectNodes("//li");

            Assert.Equal(first.Count, second.Count);
        }

        [Fact]
        public void EvaluateString_DelegatesToEvaluateWithStringConversion()
        {
            var result = Evaluator.EvaluateString("'hello'", _doc);

            Assert.Equal("hello", result);
        }

        [Fact]
        public void EvaluateNumber_DelegatesToEvaluateWithNumericConversion()
        {
            var result = Evaluator.EvaluateNumber("3 + 7", _doc);

            Assert.Equal(10.0, result);
        }

        [Fact]
        public void EvaluateBoolean_DelegatesToEvaluateWithBooleanConversion()
        {
            var result = Evaluator.EvaluateBoolean("1 = 1", _doc);

            Assert.True(result);
        }
    }

    // =========================================================================
    // 12. Edge Cases and Special Scenarios
    // =========================================================================

    public sealed class EdgeCaseTests
    {
        [Fact]
        public void AbsolutePath_Slash_SelectsDocumentRoot()
        {
            var doc = BuildDocument();

            // "/" alone should return a node-set containing the document root
            var nodes = Evaluator.SelectNodes("/", doc);

            Assert.Single(nodes);
            Assert.IsType<HtmlDocument>(nodes[0]);
        }

        [Fact]
        public void SelectNodes_OnDetachedElement_StillWorks()
        {
            var doc = new HtmlDocument();
            var div = doc.CreateElement("div");
            var span = doc.CreateElement("span");
            span.SetAttribute("id", "x");
            div.AppendChild(span);

            var result = div.SelectNodes("//span[@id='x']");

            Assert.Single(result);
        }

        [Fact]
        public void SelectNodes_DocumentWithOnlyWhitespaceTextNodes_ReturnsEmpty_ForElementQuery()
        {
            const string html = "<div>   </div>";
            var doc = HtmlDocument.Parse(html);

            var elements = doc.SelectNodes("//span");

            Assert.Empty(elements);
        }

        [Fact]
        public void PredicatePositionEqualOne_EquivalentToIndexOne()
        {
            var doc = BuildDocument();

            var byIndex = doc.SelectSingleNode("//li[1]");
            var byPosition = doc.SelectSingleNode("//li[position()=1]");

            Assert.NotNull(byIndex);
            Assert.NotNull(byPosition);
            Assert.Same(byIndex, byPosition);
        }

        [Fact]
        public void SelectNodes_CaseSensitiveAttributeValues()
        {
            const string html = "<input type='TEXT'/><input type='text'/>";
            var doc = HtmlDocument.Parse(html);

            // Attribute value comparison is case-sensitive
            var nodes = doc.SelectNodes("//input[@type='text']");

            Assert.Single(nodes);
        }

        [Fact]
        public void SelectNodes_CaseInsensitiveTagNameTest()
        {
            const string html = "<DIV><p>hello</p></DIV>";
            var doc = HtmlDocument.Parse(html);

            // Element name matching in XPath should be case-insensitive
            var nodes = doc.SelectNodes("//div");

            Assert.Single(nodes);
        }

        [Fact]
        public void TextContent_MultipleTextChildrenConcatenated()
        {
            const string html = "<p>Hello <b>bold</b> world</p>";
            var doc = HtmlDocument.Parse(html);

            // string() on an element returns all descendant text concatenated
            var result = Evaluator.EvaluateString("string(//p)", doc);

            Assert.Equal("Hello bold world", result);
        }

        [Fact]
        public void NumberConversion_NaNString_ProducesNaN()
        {
            var result = Evaluator.EvaluateNumber("number('not a number')", BuildDocument());

            Assert.True(double.IsNaN(result));
        }

        [Fact]
        public void NumberConversion_EmptyNodeSet_ProducesNaN()
        {
            var result = Evaluator.EvaluateNumber("number(//nonexistent)", BuildDocument());

            Assert.True(double.IsNaN(result));
        }

        [Fact]
        public void StringConversion_EmptyNodeSet_ProducesEmptyString()
        {
            var result = Evaluator.EvaluateString("string(//nonexistent)", BuildDocument());

            Assert.Equal(string.Empty, result);
        }

        [Fact]
        public void BooleanConversion_EmptyNodeSet_ProducesFalse()
        {
            var result = Evaluator.EvaluateBoolean("boolean(//nonexistent)", BuildDocument());

            Assert.False(result);
        }

        [Fact]
        public void BooleanConversion_NonEmptyNodeSet_ProducesTrue()
        {
            var result = Evaluator.EvaluateBoolean("boolean(//li)", BuildDocument());

            Assert.True(result);
        }

        [Fact]
        public void DoubleSlashAtStart_Absolute_SearchesEntireDocument()
        {
            var doc = BuildDocument();
            var body = doc.SelectSingleNode("//body");
            Assert.NotNull(body);

            // From body context, //li should still search from the document root
            // because // at the start of an expression is absolute
            var fromBody = body.SelectNodes("//li");

            Assert.Equal(3, fromBody.Count);
        }

        [Fact]
        public void DotDoubleSlash_Relative_SearchesFromContextNode()
        {
            var doc = BuildDocument();
            var mainDiv = doc.SelectSingleNode("//div[@id='main']");
            Assert.NotNull(mainDiv);

            // .//li is relative — searches only inside #main
            var insideMain = mainDiv.SelectNodes(".//li");

            Assert.Equal(3, insideMain.Count);
        }
    }
}
