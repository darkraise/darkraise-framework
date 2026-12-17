using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Selectors;

[Trait("Category", "Webview")]
public sealed class CssSelectorChromeTests
{
    private static readonly HtmlDocument Document = HtmlDocument.Parse(CssSelectorChromeCases.Fixture);

    private static readonly HtmlElement[] Elements = [.. Document.DescendantElements()];

    [Fact]
    public void The_fixture_has_the_elements_Chrome_built()
    {
        Assert.Equal(CssSelectorChromeCases.ElementCount, Elements.Length);
    }

    [Fact]
    public void Every_selector_is_valid_and_matches_exactly_as_in_Chrome()
    {
        var disagreements = new List<string>();
        foreach ((string selector, int[]? expected) in CssSelectorChromeCases.Plain)
        {
            string? actual = Query(Document, selector);
            string? wanted = expected is null ? null : string.Join(" ", expected);
            if (actual != wanted)
                disagreements.Add($"'{selector}': Chrome {wanted ?? "invalid"}, here {actual ?? "invalid"}");
        }
        Assert.True(disagreements.Count == 0, string.Join("\n", disagreements));
    }

    [Fact]
    public void Element_queries_scope_to_the_element_as_in_Chrome()
    {
        var disagreements = new List<string>();
        foreach ((string scopeId, string selector, int[]? expected) in CssSelectorChromeCases.Scoped)
        {
            string? actual = Query(Document.GetElementById(scopeId)!, selector);
            string? wanted = expected is null ? null : string.Join(" ", expected);
            if (actual != wanted)
                disagreements.Add($"#{scopeId} '{selector}': Chrome {wanted ?? "invalid"}, here {actual ?? "invalid"}");
        }
        Assert.True(disagreements.Count == 0, string.Join("\n", disagreements));
    }

    [Fact]
    public void Closest_and_Matches_agree_with_Chrome()
    {
        foreach ((string id, string selector, int closest, bool matches) in CssSelectorChromeCases.Ancestry)
        {
            HtmlElement element = Document.GetElementById(id)!;
            HtmlElement? found = element.Closest(selector);
            Assert.True((found is null ? -1 : Array.IndexOf(Elements, found)) == closest, $"#{id}.closest('{selector}')");
            Assert.True(element.Matches(selector) == matches, $"#{id}.matches('{selector}')");
        }
    }

    private static string? Query(HtmlNode root, string selector)
    {
        if (!CssSelector.TryParse(selector, out _))
            return null;
        return string.Join(" ", root.QuerySelectorAll(selector).Select(e => Array.IndexOf(Elements, e)));
    }
}
