using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

/// <summary>
/// The DOM's selector queries over <c>Darkraise.Text.Html</c> nodes: the selectors match against the whole
/// document, <c>:scope</c> is the node queried (the document's root element when it is the document), and no element
/// is hovered, focused or targeted.
/// </summary>
public static class HtmlSelectorExtensions
{
    /// <summary>Returns the first descendant element, in document order, that matches the selectors.</summary>
    /// <param name="node">The document, element or other node whose descendants are searched.</param>
    /// <param name="selectors">A selector list.</param>
    /// <returns>The first match, or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public static HtmlElement? QuerySelector(this HtmlNode node, string selectors)
    {
        ArgumentNullException.ThrowIfNull(node);
        CssSelector selector = CssSelector.Parse(selectors);
        SelectorContext context = ScopeOf(node);
        foreach (HtmlElement element in node.DescendantElements())
            if (selector.Matches(element, context))
                return element;
        return null;
    }

    /// <summary>Returns every descendant element, in document order, that matches the selectors.</summary>
    /// <param name="node">The document, element or other node whose descendants are searched.</param>
    /// <param name="selectors">A selector list.</param>
    /// <returns>The matches; empty when none does.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public static IReadOnlyList<HtmlElement> QuerySelectorAll(this HtmlNode node, string selectors)
    {
        ArgumentNullException.ThrowIfNull(node);
        CssSelector selector = CssSelector.Parse(selectors);
        SelectorContext context = ScopeOf(node);
        var matches = new List<HtmlElement>();
        foreach (HtmlElement element in node.DescendantElements())
            if (selector.Matches(element, context))
                matches.Add(element);
        return matches;
    }

    /// <summary>Returns whether the element matches the selectors, with <c>:scope</c> the element itself.</summary>
    /// <param name="element">The element.</param>
    /// <param name="selectors">A selector list.</param>
    /// <returns>Whether it matches.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public static bool Matches(this HtmlElement element, string selectors)
    {
        ArgumentNullException.ThrowIfNull(element);
        return CssSelector.Parse(selectors).Matches(element, ScopeOf(element));
    }

    /// <summary>
    /// Returns the element itself or its nearest ancestor element that matches the selectors, with <c>:scope</c> the
    /// element.
    /// </summary>
    /// <param name="element">The element to start from.</param>
    /// <param name="selectors">A selector list.</param>
    /// <returns>The closest match, or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public static HtmlElement? Closest(this HtmlElement element, string selectors)
    {
        ArgumentNullException.ThrowIfNull(element);
        CssSelector selector = CssSelector.Parse(selectors);
        SelectorContext context = ScopeOf(element);
        for (HtmlElement? candidate = element; candidate is not null; candidate = candidate.ParentElement)
            if (selector.Matches(candidate, context))
                return candidate;
        return null;
    }

    private static SelectorContext ScopeOf(HtmlNode node) => SelectorContext.None.WithScope(node as HtmlElement);
}
