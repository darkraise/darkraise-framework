using Darkraise.Css.Cascade;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

/// <summary>
/// The element states a match reads that the DOM does not hold: the page runtime sets them; a query outside a page
/// uses <see cref="None"/>, where no element is hovered, active, focused or targeted.
/// </summary>
internal sealed class SelectorContext
{
    // Shared for good, so it keeps no sibling indexes: the documents it is used with change.
    internal static readonly SelectorContext None = new() { Siblings = null };

    // The element :scope and a nesting selector outside a nested rule represent; null is the document's root element.
    internal HtmlElement? Scope { get; init; }

    // The host of the shadow tree whose sheet is matched; null for a sheet of the document, and for a query.
    internal HtmlElement? ShadowHost { get; set; }

    // :hover and :active match this element and its ancestors, and the controls of the labels among them alone (HTML §4.16.3).
    internal HtmlElement? Hovered { get; set; }

    internal HtmlElement? Active { get; set; }

    internal HtmlElement[] HoveredControls { get; set; } = [];

    internal HtmlElement[] ActiveControls { get; set; } = [];

    internal HtmlElement? Focused { get; set; }

    internal bool FocusVisible { get; set; }

    internal HtmlElement? Target { get; set; }

    // A field's checkedness once a script or a click changed it; null reads the markup's checked and selected.
    internal Func<HtmlElement, bool>? IsChecked { get; set; }

    // A checkbox that a script made show neither state, which the page alone knows; null matches none.
    internal Func<HtmlElement, bool>? IsIndeterminate { get; set; }

    // The states of a form control that its value decides, which the page alone knows; null matches none.
    internal Func<HtmlElement, PseudoClass, bool>? HasFieldState { get; set; }

    // :modal, which the page alone knows; null matches nothing.
    internal Func<HtmlElement, bool>? IsModal { get; set; }

    // :popover-open, the page's to know as well.
    internal Func<HtmlElement, bool>? IsPopoverOpen { get; set; }

    // Kept while the document and the states above stay as they are; whoever changes them clears it.
    internal SiblingIndexes? Siblings { get; private init; } = new();

    // The answers of :has() for the document as it is; only an engine that asks again after a change keeps them.
    internal HasAnswers? HasAnswers { get; set; }

    // What bounds the matches made with this context, or null for nothing.
    internal ISelectorMeter? Meter { get; set; }

    internal SelectorContext WithScope(HtmlElement? scope) =>
        new()
        {
            Scope = scope,
            ShadowHost = ShadowHost,
            Hovered = Hovered,
            Active = Active,
            HoveredControls = HoveredControls,
            ActiveControls = ActiveControls,
            Focused = Focused,
            FocusVisible = FocusVisible,
            Target = Target,
            IsChecked = IsChecked,
            IsIndeterminate = IsIndeterminate,
            IsModal = IsModal,
            IsPopoverOpen = IsPopoverOpen,
            HasFieldState = HasFieldState,
            Meter = Meter,
        };

    // The walks of a match, each node passed counted: a long run of text lies between two elements as well.

    internal HtmlElement? PreviousOf(HtmlElement element)
    {
        // Its shadow tree knows a host without what is around it, as ParentOf does.
        if (element == ShadowHost)
            return null;
        if (Meter is not { } meter)
            return element.PreviousElementSibling;
        for (HtmlNode? node = element.PreviousSibling; node is not null; node = node.PreviousSibling)
        {
            meter.Step(1);
            if (node is HtmlElement previous)
                return previous;
        }
        return null;
    }

    internal HtmlElement? NextOf(HtmlElement element)
    {
        if (element == ShadowHost)
            return null;
        if (Meter is not { } meter)
            return element.NextElementSibling;
        for (HtmlNode? node = element.NextSibling; node is not null; node = node.NextSibling)
        {
            meter.Step(1);
            if (node is HtmlElement next)
                return next;
        }
        return null;
    }

    internal IEnumerable<HtmlElement> ChildrenOf(HtmlNode parent)
    {
        for (HtmlNode? node = TreeIn(parent).FirstChild; node is not null; node = node.NextSibling)
        {
            Meter?.Step(1);
            if (node is HtmlElement child)
                yield return child;
        }
    }

    // The host of the tree is around all of it, for the selectors of its sheets, and nothing is around the host.
    internal HtmlElement? ParentOf(HtmlElement element) =>
        element.ParentNode switch
        {
            _ when element == ShadowHost => null,
            HtmlElement parent => parent,
            HtmlShadowRoot root when root.Host == ShadowHost => ShadowHost,
            _ => null,
        };

    internal IEnumerable<HtmlElement> DescendantsOf(HtmlNode around)
    {
        HtmlNode root = TreeIn(around);
        return Meter is null ? root.DescendantElements() : Counted(root, Meter);
    }

    // What the sheets of a tree see in its host is the tree.
    private HtmlNode TreeIn(HtmlNode node) =>
        node is HtmlElement { ShadowRoot: { } shadow } element && element == ShadowHost ? shadow : node;

    private static IEnumerable<HtmlElement> Counted(HtmlNode root, ISelectorMeter meter)
    {
        foreach (HtmlNode node in root.Descendants())
        {
            meter.Step(1);
            if (node is HtmlElement element)
                yield return element;
        }
    }

    // An attribute's text, about to be read once.
    internal string Read(string text)
    {
        if (text.Length >= 256)
            Meter?.Step(text.Length >> 8);
        return text;
    }
}
