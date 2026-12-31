using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

/// <summary>
/// A selector list of Selectors Level 4, as <c>querySelectorAll()</c> and <c>matches()</c> take it: the subset
/// <c>src/Darkraise/Css/README.md</c> lists, with what Chrome accepts and refuses inside it.
/// </summary>
public sealed class CssSelector
{
    private readonly ComplexSelector[] _elementSelectors;
    private NestingSelector? _nesting;

    private CssSelector(ComplexSelector[] selectors)
    {
        Selectors = selectors;
        _elementSelectors = [.. selectors.Where(s => s.PseudoElement == CssPseudoElement.None && s.Reach < Combinator.Slotted)];
    }

    // `&` in the rules nested in this one, shared by all of them. It cannot represent pseudo-elements (CSS Nesting §3).
    private NestingSelector Nesting => _nesting ??= new NestingSelector(_elementSelectors);

    internal ComplexSelector[] Selectors { get; }

    /// <summary>Parses a selector list.</summary>
    /// <param name="selectors">The selector list, such as <c>"ul &gt; li:first-child, .card:has(img)"</c>.</param>
    /// <returns>The parsed list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> is null.</exception>
    /// <exception cref="FormatException">The text is not a valid selector list.</exception>
    public static CssSelector Parse(string selectors) =>
        TryParse(selectors, out CssSelector? selector)
            ? selector
            : throw new FormatException($"'{selectors}' is not a valid selector.");

    /// <summary>Parses a selector list, or reports that the text is not one.</summary>
    /// <param name="selectors">The selector list.</param>
    /// <param name="selector">The parsed list, or null when the text is not valid.</param>
    /// <returns>Whether the text is a valid selector list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> is null.</exception>
    public static bool TryParse(string selectors, [NotNullWhen(true)] out CssSelector? selector)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        List<CssComponentValue> values = CssParser.ParseComponentValues(selectors, CssLimits.Default, CancellationToken.None);
        ComplexSelector[]? list = SelectorParser.Parse(values, parent: null);
        selector = list is null ? null : new CssSelector(list);
        return selector is not null;
    }

    // A style rule's prelude, with the enclosing style rule's selector for a nested rule; null when it is not valid,
    // which drops the rule.
    internal static CssSelector? ParseRule(IReadOnlyList<CssComponentValue> prelude, CssSelector? parent) =>
        SelectorParser.Parse(prelude, parent?.Nesting) is { } list ? new CssSelector(list) : null;

    /// <summary>
    /// Gets whether the element matches one of the selectors. No element is hovered, focused or targeted, and
    /// <c>:scope</c> is the document's root element, as in a style sheet; a selector with a pseudo-element matches no
    /// element.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>Whether the element matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is null.</exception>
    public bool Matches(HtmlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return Matches(element, SelectorContext.None.WithScope(null));
    }

    internal bool Matches(HtmlElement element, SelectorContext context) =>
        SelectorMatcher.MatchesAny(_elementSelectors, element, context, anchor: null);

    /// <summary>Gets the selector list written back in its canonical form, such as <c>ul &gt; li:nth-child(2n+1)</c>.</summary>
    /// <returns>The selector list as text.</returns>
    public override string ToString()
    {
        var builder = new StringBuilder();
        CssSerializer.WriteList(builder, Selectors);
        return builder.ToString();
    }
}
