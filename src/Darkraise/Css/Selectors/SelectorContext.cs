using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

/// <summary>
/// The element states a match reads that the DOM does not hold: the page runtime sets them; a query outside a page
/// uses <see cref="None"/>, where no element is hovered, active, focused or targeted.
/// </summary>
internal sealed class SelectorContext
{
    internal static readonly SelectorContext None = new();

    // The element :scope and a nesting selector outside a nested rule represent; null is the document's root element.
    internal HtmlElement? Scope { get; init; }

    // :hover and :active match this element and its ancestors.
    internal HtmlElement? Hovered { get; set; }

    internal HtmlElement? Active { get; set; }

    internal HtmlElement? Focused { get; set; }

    internal bool FocusVisible { get; set; }

    internal HtmlElement? Target { get; set; }

    // A field's checkedness once a script or a click changed it; null reads the markup's checked and selected.
    internal Func<HtmlElement, bool>? IsChecked { get; set; }

    internal SelectorContext WithScope(HtmlElement? scope) =>
        new()
        {
            Scope = scope,
            Hovered = Hovered,
            Active = Active,
            Focused = Focused,
            FocusVisible = FocusVisible,
            Target = Target,
            IsChecked = IsChecked,
        };
}
