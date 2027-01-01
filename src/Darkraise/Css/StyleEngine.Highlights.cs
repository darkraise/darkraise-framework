using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

/// <summary>
/// What the rules of one <c>::highlight()</c> give a text: for each thing they can set, the style that has it, or null where
/// no rule sets it.
/// </summary>
internal sealed record HighlightStyle(
    ComputedStyle? Color,
    ComputedStyle? Fill,
    ComputedStyle? Background,
    ComputedStyle? Decoration,
    ComputedStyle? Shadow
);

// The styles of the highlights that a script registered (CSS Custom Highlight API 1 §4, CSS Pseudo-Elements 4 §3.5).
public sealed partial class StyleEngine
{
    private static readonly CssProperty HighlightColor = CssProperties.Find("color")!;
    private static readonly CssProperty HighlightFill = CssProperties.Find("-webkit-text-fill-color")!;
    private static readonly CssProperty HighlightBackground = CssProperties.Find("background-color")!;
    private static readonly CssProperty HighlightLine = CssProperties.Find("text-decoration-line")!;
    private static readonly CssProperty HighlightShadow = CssProperties.Find("text-shadow")!;

    // The pseudo-element whose rules are matched while that is Highlight.
    private string? _highlight;

    /// <summary>Gets whether any rule is for a highlight.</summary>
    internal bool HasHighlightRules
    {
        get
        {
            Update();
            return _rules!.HasPseudo(CssPseudoElement.Highlight)
                || _treeRules.Any(rules => rules.HasPseudo(CssPseudoElement.Highlight));
        }
    }

    /// <summary>
    /// Gets what the rules of a highlight give the texts of an element. What they do not set comes from the same highlight of
    /// the element around it, and not from the element.
    /// </summary>
    internal HighlightStyle? HighlightOf(
        HtmlElement element,
        string highlight,
        Dictionary<(HtmlElement Element, string Highlight), HighlightStyle?> known
    )
    {
        List<HtmlElement>? around = null;
        HighlightStyle? style = null;
        for (HtmlElement? at = element; at is not null; at = FlatTree.Parent(at))
        {
            Context.Meter?.Step(1);
            if (known.TryGetValue((at, highlight), out style))
                break;
            (around ??= []).Add(at);
        }
        for (int i = (around?.Count ?? 0) - 1; i >= 0; i--)
            known[(around![i], highlight)] = style = Over(style, around[i], highlight);
        return style;
    }

    private HighlightStyle? Over(HighlightStyle? around, HtmlElement element, string highlight)
    {
        if (!_styles.TryGetValue(element, out ElementStyle? data))
            return around;
        ComputedStyle style = HighlightOf(element, highlight, data, out MatchedRules matched);
        if (matched.Rules.Length == 0)
            return around;
        return new HighlightStyle(
            Set(HighlightColor) ?? around?.Color,
            Set(HighlightFill) ?? around?.Fill,
            Set(HighlightBackground) ?? around?.Background,
            Set(HighlightLine) ?? around?.Decoration,
            Set(HighlightShadow) ?? around?.Shadow
        );

        ComputedStyle? Set(CssProperty property) =>
            Array.Exists(matched.Rules, rule => rule.Block.Declares(property)) ? style : null;
    }

    private ComputedStyle HighlightOf(HtmlElement element, string highlight, ElementStyle data, out MatchedRules matched)
    {
        _highlight = highlight;
        ComputedStyle style = PseudoStyle(element, CssPseudoElement.Highlight, data.Style, out CascadeInput input);
        matched = input.Matched;
        return style;
    }

    // The name in "::highlight(name)", or null for another text.
    internal static string? NameIn(string pseudoElement) =>
        pseudoElement.StartsWith("::highlight(", StringComparison.OrdinalIgnoreCase)
        && CssDeclarationParser.Components(pseudoElement[2..]) is [CssFunction function]
            ? SelectorParser.HighlightName(function.Arguments)
            : null;
}
